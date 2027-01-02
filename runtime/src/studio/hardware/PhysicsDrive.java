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
    private record Batch(long Seq, long AtMs, Command[] Commands) {}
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

    PhysicsDrive(String config, PartWiring.Link[] links, PlanarDrive.Pose initial) {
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
        exchange(new Batch(++seq,(seq-1)*20,commands));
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
