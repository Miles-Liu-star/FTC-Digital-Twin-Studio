package studio.hardware;

import com.google.gson.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;

/** One child and one outstanding request per initialized OpMode. No UI clock or pose writes. */
final class PhysicsDrive implements AutoCloseable {
    record Command(double Power, boolean Brake, boolean Enabled, Double Speed, boolean Regulate) {}
    private record Mount(String Name, String Id, int Direction, Double Ticks) {}
    private record Init(JsonObject Rig, Mount[] Mounts, double[] Start) {}
    private record Input(String Id,double Power,Double Rpm,boolean Brake,boolean Enabled) {}
    private record Batch(long Seq, long AtMs, Command[] Commands,Input[] Inputs) {}
    private final Map<String,PartWiring.Link> mechanisms=new LinkedHashMap<>();
    private final Set<String> physicalAxes=new HashSet<>();

    private Input input(PartWiring.Link link) {
        String id=link.binding().nodeId();
        if (link.device() instanceof VirtualMotor motor) {
            var c=motor.command();
            Double rpm=c.Speed()==null ? null : c.Speed()*60/(2*Math.PI);
            return new Input(id,c.Power(),rpm,c.Brake(),c.Enabled());
        }
        double output=link.output();
        if (link.device() instanceof VirtualServo) {
            // BioBuzz small blocker PWM endpoints. Unwritten PWM stays closed.
            output=Double.isFinite(output) ? Math.max(0,Math.min(1,(.64-output)/.19)) : 0;
        }
        return new Input(id,output,null,true,true);
    }

    private void readMechanisms(JsonObject next) throws IOException {
        if (physicalAxes.isEmpty()) return;
        var remaining=new HashSet<>(physicalAxes);
        for (var item:next.getAsJsonArray("axes")) {
            var a=item.getAsJsonObject();
            String id=a.get("Id").getAsString();
            if (!remaining.remove(id)) throw new IOException("Unexpected mechanism axis");
            var link=mechanisms.get(id);
            if (link==null || !(link.device() instanceof VirtualMotor motor)) continue;
            boolean flywheel=a.get("Role").getAsString().equals("Flywheel");
            double ticks=link.binding().ticksPerRevolution()!=null ? link.binding().ticksPerRevolution() :
                    motor.resolution()!=null ? motor.resolution() : flywheel ? 28 : 224;
            int sign=link.binding().direction();
            motor.feedback(sign*number(a,"Angle"),sign*number(a,"Rpm"),Math.abs(number(a,"Current")),
                    ticks,flywheel ? 6000 : 750);
        }
        if (!remaining.isEmpty()) throw new IOException("Incomplete mechanism feedback");
    }
    private final Gson gson = new Gson();
    private final VirtualMotor[] motors = new VirtualMotor[4];
    private final Mount[] mounts = new Mount[4];
    private final ExecutorService io = Executors.newSingleThreadExecutor(r -> {
        Thread t = new Thread(r,"PhysicsHost IPC");
        t.setDaemon(true);
        return t;
    });
    private final Process host;
    private final BufferedReader input;
    private final BufferedWriter output;
    private long seq;
    private JsonObject frame;
    private PlanarDrive.Pose pose;

    PhysicsDrive(String config, PartWiring.Link[] links, List<PartWiring.Link> resolved, PlanarDrive.Pose initial, JsonElement groundPieces) {
        pose = initial;
        var rig = JsonParser.parseString(config).getAsJsonObject();
        var ids = new HashSet<String>();
        for (var wheel : rig.getAsJsonArray("Wheels")) ids.add(wheel.getAsJsonObject().get("Id").getAsString());
        for (int i=0;i<4;i++) {
            var b = links[i].binding();
            if (!ids.remove(b.nodeId())) throw new IllegalArgumentException("Unknown physical mount "+b.nodeId());
            motors[i] = (VirtualMotor)links[i].device();
            mounts[i] = new Mount(b.hardwareName(),b.nodeId(),b.direction(),
                    b.ticksPerRevolution()!=null ? b.ticksPerRevolution() : motors[i].resolution());
        }
        if (rig.has("Mechanism") && !rig.get("Mechanism").isJsonNull()) {
            if (groundPieces!=null && groundPieces.isJsonArray()) {
                var mechanism=rig.getAsJsonObject("Mechanism");
                var pieces=mechanism.has("Pieces") && mechanism.get("Pieces").isJsonArray()
                        ? mechanism.getAsJsonArray("Pieces") : new JsonArray();
                pieces.addAll(groundPieces.getAsJsonArray());
                mechanism.add("Pieces",pieces);
            }
            for (var item:rig.getAsJsonObject("Mechanism").getAsJsonArray("Parts")) {
                var part=item.getAsJsonObject();
                if (!part.has("Role") || part.get("Role").isJsonNull()) continue;
                var id=part.get("Id").getAsString();
                if (!physicalAxes.add(id)) throw new IllegalArgumentException("Duplicate spindle");
                var match=resolved.stream().filter(l->l.binding().nodeId().equals(id)).findFirst();
                part.addProperty("Bound",match.isPresent());
                if (match.isEmpty()) continue;
                var link=match.get();
                boolean gate=part.get("Role").getAsString().equals("Gate");
                if (gate!=(link.device() instanceof VirtualServo))
                    throw new IllegalArgumentException("Expected positional servo on gate, motor or CRServo on spindle");
                part.addProperty("Direction",link.binding().direction());
                mechanisms.put(id,link);
            }
        }
        String exe = System.getenv().getOrDefault("FTC_PHYSICS_HOST",
                "PhysicsHost/bin/Release/net10.0/win-x64/PhysicsHost.exe");
        try {
            host = new ProcessBuilder(exe,"drive").redirectError(ProcessBuilder.Redirect.INHERIT).start();
            input = host.inputReader(StandardCharsets.UTF_8);
            output = host.outputWriter(StandardCharsets.UTF_8);
        } catch (IOException e) {
            io.shutdownNow();
            throw new IllegalStateException("Cannot start PhysicsHost: "+exe,e);
        }
        exchange(new Init(rig,mounts,new double[]{pose.xMm(),pose.yMm(),pose.headingRad()}));
    }

    private void exchange(Object request) {
        try {
            var line = gson.toJson(request);
            var result = io.submit(() -> {
                output.write(line);
                output.newLine();
                output.flush();
                return input.readLine();
            }).get(seq==0 ? 12 : 3,TimeUnit.SECONDS);
            if (result == null) throw new EOFException("PhysicsHost disconnected");
            var next = JsonParser.parseString(result).getAsJsonObject();
            if (next.get("seq").getAsLong()!=seq || next.get("ms").getAsLong()!=seq*20)
                throw new IOException("Expired physics frame");
            next.remove("micros"); // Wall time is deliberately excluded from deterministic replay.
            var states = next.getAsJsonArray("motors");
            if (states.size()!=4) throw new IOException("Incomplete axle feedback");
            for (int i=0;i<4;i++) {
                var m = states.get(i).getAsJsonObject();
                if (!mounts[i].Id.equals(m.get("Id").getAsString())) throw new IOException("Axle ID mismatch");
                motors[i].feedback(number(m,"Angle"),number(m,"Rpm"),number(m,"Current"),
                        number(m,"Ticks"), number(m,"FreeRpm"));
            }
            readMechanisms(next);
            frame = next;
        } catch (Exception failure) {
            close();
            if (failure instanceof InterruptedException) Thread.currentThread().interrupt();
            if (failure instanceof ExecutionException || failure instanceof EOFException)
                throw new IllegalStateException("PhysicsHost disconnected at frame "+seq);
            throw new IllegalStateException("PhysicsHost frame "+seq+" failed: "+failure,failure);
        }
    }

    private static double number(JsonObject o,String field) { return o.get(field).getAsDouble(); }
    JsonObject frame() { return frame; }
    PlanarDrive.Pose pose() { return pose; }

    PlanarDrive.Motion advance(double seconds) {
        if (Math.abs(seconds-.020)>1e-9) throw new IllegalArgumentException("Expected 20 ms control period");
        var commands = Arrays.stream(motors).map(VirtualMotor::command).toArray(Command[]::new);
        exchange(new Batch(++seq,(seq-1)*20,commands,mechanisms.values().stream().map(this::input).toArray(Input[]::new)));
        var p = frame.getAsJsonObject("position");
        double delta = Math.IEEEremainder(number(frame,"yaw")-pose.headingRad(),2*Math.PI);
        double mid = pose.headingRad()+delta/2;
        var next = new PlanarDrive.Pose(number(p,"X")*1000,number(p,"Y")*1000,pose.headingRad()+delta);
        double dx = next.xMm()-pose.xMm(), dy = next.yMm()-pose.yMm();
        pose = next;
        return new PlanarDrive.Motion(dx*Math.cos(mid)+dy*Math.sin(mid),dy*Math.cos(mid)-dx*Math.sin(mid),
                delta,pose.headingRad(),number(frame,"pitch"),number(frame,"roll"));
    }

    @Override public void close() {
        if (host.isAlive()) host.destroyForcibly();
        io.shutdownNow();
    }
}
