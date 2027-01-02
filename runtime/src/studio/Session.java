package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.DesktopServices;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.LinearOpMode;
import com.qualcomm.robotcore.eventloop.opmode.OpModeManagerImpl.ForceStopException;
import studio.hardware.VirtualHardware;
import studio.hardware.FieldCollision;
import studio.hardware.PartWiring;

import java.io.IOException;
import java.nio.file.Path;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.locks.ReentrantLock;

/** One serialized command stream. Only step advances the simulation clock. */
final class Session implements AutoCloseable {
    private enum State { IDLE, SELECTED, INITIALIZING, INIT, RUNNING, STOPPING, STOPPED, ERROR }
    enum ErrorCategory { RUNTIME_INITIALIZATION, HARDWARE_REGISTRATION, HARDWARE_EXECUTION, OPMODE_EXECUTION, INPUT, TELEMETRY }
    static final class Rejected extends IllegalStateException {
        Rejected(String message) { super(message); }
    }

    private final TeamProject project;
    private final ReentrantLock commands = new ReentrantLock(true);
    private Path config;
    private TeamProject.Mode selected;
    private boolean explicitSelection;
    private OpMode mode;
    private boolean linearMode;
    private VirtualHardware hardware;
    private FieldCollision collision = FieldCollision.BIOBUZZ;
    private VirtualHardware.Model model = new VirtualHardware.Model(null, null);
    private DesktopServices services;
    private volatile RunThreads threads;
    private volatile State state = State.IDLE;
    private ErrorCategory phase = ErrorCategory.RUNTIME_INITIALIZATION;
    private String stage = "list";
    private Map<String,Object> lastError;
    private boolean unsafe;
    private long tick, startedAt = -1;

    Session(Path root, Path config) throws IOException {
        this.project = root == null ? null : new TeamProject(root);
        this.config = config;
    }

    Map<String, Object> execute(JsonObject request) throws ReflectiveOperationException, IOException {
        if (!commands.tryLock()) {
            if (!"stop".equals(required(request, "cmd"))) throw new Rejected("Command in progress: " + state);
            interruptCallback();
            commands.lock();
        }
        try {
            if (unsafe) throw new Rejected("Thread cleanup failed. Reload the runtime.");
            return dispatch(request);
        } catch (Rejected invalid) {
            throw invalid;
        } catch (ReflectiveOperationException | IOException | RuntimeException | Error error) {
            abort(error);
            throw error;
        } finally {
            commands.unlock();
        }
    }

    void interruptCallback() {
        var group = threads;
        if (group != null && state != State.STOPPING) group.interruptCallback();
    }

    private Map<String,Object> dispatch(JsonObject request) throws IOException, ReflectiveOperationException {
        phase = ErrorCategory.RUNTIME_INITIALIZATION;
        String command = stage = required(request, "cmd");
        switch (command) {
            case "testBinding" -> {
                var candidate = readModel(request);
                if (hardware == null || config == null || candidate.spec() == null) throw new Rejected("No hardware or wiring");
                try {
                    var bench = new VirtualHardware(config);
                    try {
                        if (!bench.profile().equals(hardware.profile())) throw new Rejected("Reload changed hardware profile");
                        bench.installPartWiring(candidate.spec());
                        var result = new LinkedHashMap<String,Object>();
                        result.put("state", state);
                        result.put("tick", tick);
                        bench.testBinding(required(request,"bindingId"), candidate.spec(), result);
                        return result;
                    } finally { bench.stop(); }
                } catch (IOException | RuntimeException error) { throw new Rejected(error.getMessage()); }
            }
            case "fieldEdit" -> {
                require(!active(), command);
                try {
                    var gson = new com.google.gson.Gson();
                    var result = collision.edit(gson.fromJson(request.get("startPose"), double[].class),
                            gson.fromJson(request.get("pieces"), double[][].class), request.get("moving").getAsInt(),
                            gson.fromJson(request.get("target"), double[].class));
                    return Map.of("state", state, "tick", tick, "legal", result != null,
                            "position", result == null ? new double[0] : result);
                } catch (RuntimeException error) {
                    throw new Rejected("Invalid field edit query");
                }
            }
            case "collisions" -> {
                // A failed swap is a rejected command, never an OpMode failure.
                var candidate = readModel(request);
                if (active() && (model.spec()!=null && model.spec().rig()!=null ||
                        candidate.spec()!=null && candidate.spec().rig()!=null))
                    throw new Rejected("Stop the OpMode before changing a physical drivetrain");
                boolean probe = request.has("probe") && request.get("probe").getAsBoolean();
                try {
                    var geometry = candidate.install(hardware, null, probe);
                    if (!probe) {
                        model = candidate;
                        collision = geometry;
                    }
                } catch (IllegalArgumentException error) {
                    throw new Rejected(error.getMessage());
                }
                var installed = new LinkedHashMap<String,Object>();
                installed.put("state", state);
                installed.put("collisionApplied", true);
                installed.put("tick", tick);
                if (!probe && hardware != null) hardware.reportPartWiring(installed);
                return installed;
            }
            case "list" -> {
                require(!active(), command);
                if (project != null) project.refresh();
                List<TeamProject.Mode> modes = project == null ? List.of() : project.modes();
                if (selected != null && !modes.contains(selected)) {
                    selected = null;
                    explicitSelection = false;
                    clearRun();
                    state = State.IDLE;
                }
                var reply = new LinkedHashMap<String, Object>();
                reply.put("opModes", modes);
                if (config != null && state == State.IDLE && !(request.has("discoverOnly") && request.get("discoverOnly").getAsBoolean())) {
                    try { registerHardware(config); lastError = null; }
                    catch (IOException | RuntimeException | LinkageError error) {
                        lastError = Main.detail(error, this);
                        reply.put("errorCategory", ErrorCategory.HARDWARE_REGISTRATION);
                        reply.put("error", error.toString());
                    }
                }
                if (selected == null && request.has("autoSelect") && request.get("autoSelect").getAsBoolean()) {
                    var enabled = modes.stream().filter(TeamProject.Mode::supported).toList();
                    if (!enabled.isEmpty()) {
                        selected = enabled.stream().filter(m -> m.kind().equals("TeleOp")).findFirst().orElse(enabled.get(0));
                        explicitSelection = true;
                        state = State.SELECTED;
                    }
                }
                reply.put("state", state);
                reply.put("diagnostics", diagnostics());
                if (hardware != null) {
                    reply.put("hubCount", hardware.hubCount());
                    reply.put("actuators", hardware.actuators());
                }
                return reply;
            }
            case "select" -> {
                require(!active(), command);
                require(project != null, command);
                var choice = project.resolve(required(request, "className"));
                if (!choice.supported()) throw new Rejected(choice.reason());
                clearRun();
                explicitSelection = true;
                selected = choice;
                state = State.SELECTED;
            }
            case "init" -> init(request);
            case "start" -> {
                require(state == State.INIT, command);
                if (ended()) break;
                sensorInput(request);
                phase = ErrorCategory.OPMODE_EXECUTION;
                stage = "start";
                startedAt = tick;
                state = State.RUNNING;
                if (mode instanceof LinearOpMode) {
                    applyInput(request);
                    services.start(mode);
                } else {
                    services.start(mode);
                    applyInput(request);
                    callback(mode::start);
                }
            }
            case "step" -> {
                require(active(), command);
                if (ended()) break;
                sensorInput(request);
                phase = ErrorCategory.OPMODE_EXECUTION;
                stage = "hardware.advance";
                hardware.advance(DesktopPlatform.STEP_NS / 1e9);
                DesktopPlatform.advance();
                tick++;
                if (mode instanceof LinearOpMode linear) {
                    stage = "runOpMode";
                    services.iterate(linear, Gamepads.sample(request, "gamepad1"), Gamepads.sample(request, "gamepad2"));
                    ended();
                } else {
                    applyInput(request);
                    boolean waiting = state == State.INIT;
                    stage = waiting ? "init_loop" : "loop";
                    callback(() -> {
                        if (waiting) mode.init_loop(); else mode.loop();
                    });
                }
            }
            case "status" -> { if (active()) ended(); }
            case "stop" -> {
                require(active() || state == State.STOPPED, command);
                if (active()) {
                    phase = ErrorCategory.OPMODE_EXECUTION;
                    if (!ended()) finish(true);
                }
            }
            case "reset" -> resetRobot(config, startPose(request));
            case "apply" -> {
                phase = ErrorCategory.HARDWARE_REGISTRATION;
                resetRobot(Path.of(required(request, "config")).toAbsolutePath().normalize(), null);
            }
            default -> throw new Rejected("Unknown command " + command);
        }
        var frame = snapshot();
        if (command.equals("apply") || command.equals("reset")) frame.put("hubCount", hardware.hubCount());
        if (command.equals("init") || command.equals("apply") || command.equals("reset")) {
            frame.put("actuators", hardware.actuators());
            var scene = hardware.sceneLayout();
            if (scene != null) frame.put("scene", scene);
        }
        if (command.equals("init")) {
            frame.put("profile", hardware.profile());
            frame.put("sdk", "12.0.0");
            frame.put("stepNanos", DesktopPlatform.STEP_NS);
        }
        return frame;
    }

    private static VirtualHardware.Model readModel(JsonObject request) {
        try {
            var gson = new com.google.gson.Gson();
            if (request.has("mechanism") && !request.get("mechanism").isJsonNull())
                throw new IllegalArgumentException("Legacy articulated recording: re-record with the migrated robot model");
            var spec = gson.fromJson(request.get("wiringSpec"), PartWiring.Spec.class);
            PartWiring.validate(spec);
            var value = request.get("bodies");
            if (value == null) throw new Rejected("Missing collision geometry");
            return new VirtualHardware.Model(spec, gson.fromJson(value, double[][].class));
        } catch (Rejected rejected) {
            throw rejected;
        } catch (RuntimeException error) {
            throw new Rejected("Invalid collision geometry: " + error.getMessage());
        }
    }

    private static String required(JsonObject request, String key) {
        if (!request.has(key) || !request.get(key).isJsonPrimitive() || !request.getAsJsonPrimitive(key).isString())
            throw new IllegalArgumentException("Missing string " + key);
        return request.get(key).getAsString();
    }

    private boolean active() { return state == State.INIT || state == State.RUNNING; }

    private void require(boolean valid, String cmd) {
        if (!valid) throw new Rejected("Cannot " + cmd + " in " + state);
    }

    private double[] startPose(JsonObject request) {
        if (!request.has("startPose")) return null;
        double[] pose;
        try { pose = new com.google.gson.Gson().fromJson(request.get("startPose"), double[].class); }
        catch (RuntimeException error) { throw new Rejected("Invalid start pose"); }
        if (pose == null || pose.length != 3 || !java.util.Arrays.stream(pose).allMatch(Double::isFinite))
            throw new Rejected("Invalid start pose");
        return pose;
    }

    private void registerHardware(Path candidate) throws IOException { registerHardware(candidate, null); }

    private void registerHardware(Path candidate, double[] start) throws IOException {
        phase = ErrorCategory.HARDWARE_REGISTRATION;
        if (candidate == null) throw new Rejected("No robot configuration selected");
        VirtualHardware replacement;
        try { replacement = new VirtualHardware(candidate); }
        catch (IOException | RuntimeException | LinkageError failure) {
            // An invalid edited active file must not inherit the last registry's ready counts.
            if (candidate.equals(config) && hardware != null) {
                hardware.stop();
                hardware = null;
            }
            throw failure;
        }
        try {
            collision = model.install(replacement, start, false);
        } catch (IllegalArgumentException error) {
            replacement.stop();
            throw new Rejected(error.getMessage());
        }
        if (hardware != null) hardware.stop();
        hardware = replacement;
        config = candidate;
        phase = ErrorCategory.RUNTIME_INITIALIZATION;
    }

    private void clearRun() {
        services = null;
        mode = null;
        linearMode = false;
        threads = null;
        lastError = null;
        tick = 0;
        startedAt = -1;
        DesktopPlatform.reset();
    }

    private void resetRobot(Path candidate, double[] start) throws IOException {
        if (active() && !ended()) finish(true);
        stage = "reset";
        clearRun();
        OpMode.blackboard.clear();
        if (!explicitSelection) selected = null;
        registerHardware(candidate, start);
        state = State.IDLE;
    }

    private void init(JsonObject request) throws IOException {
        require(!active(), "init");
        String id = request.has("className") ? required(request, "className")
                : selected == null ? "" : selected.className();
        if (project == null) throw new Rejected("No project loaded");
        if (id.isBlank()) throw new Rejected("Select an OpMode before INIT");
        // Legacy JSONL recordings select and initialize atomically. A separate select locks the target.
        if (explicitSelection && !id.equals(selected.className())) throw new Rejected("INIT target differs from selection");
        // A standalone recording carries its starting geometry with INIT.
        if (request.has("bodies")) model = readModel(request);
        var start = startPose(request);
        state = State.INITIALIZING;
        clearRun();
        project.refresh();
        var target = project.resolve(id);
        if (explicitSelection && !selected.equals(target))
            throw new IllegalStateException("TeamCode registration changed. Reload the program list.");
        selected = target;
        if (!target.supported()) throw new IllegalArgumentException(target.reason());
        OpMode.blackboard.clear();
        registerHardware(config, start);
        hardware.startPhysics(model,request.get("groundPieces"));
        threads = new RunThreads();
        threads.invoke(() -> {
            try {
                mode = project.load(id);
            } catch (ReflectiveOperationException error) {
                throw new IllegalStateException("Cannot instantiate " + id, error);
            }
            services = new DesktopServices(mode, hardware.hardwareMap());
            mode.resetRuntime();
            applyInput(request);
            if (mode instanceof LinearOpMode linear) {
                linearMode = true;
                services.initLinear(linear);
            }
        }, false);
        if (!(mode instanceof LinearOpMode)) callback(() -> { mode.internalPreInit(); mode.init(); });
        if (state == State.INITIALIZING) state = State.INIT;
    }

    private boolean ended() {
        phase = ErrorCategory.OPMODE_EXECUTION;
        stage = "background";
        threads.check();
        if (mode instanceof LinearOpMode linear) {
            stage = "runOpMode";
            if (!services.finished(linear)) return false;
        } else if (!services.stopping()) return false;
        finish(true);
        return true;
    }

    // Lookups and publications can fail inside arbitrary TeamCode callbacks or the
    // asynchronous SDK worker. Identify the failing subsystem across wrapped causes.
    ErrorCategory errorCategory(Throwable error) {
        var seen = java.util.Collections.newSetFromMap(new java.util.IdentityHashMap<Throwable,Boolean>());
        for (Throwable cause = error; cause != null && seen.add(cause); cause = cause.getCause()) {
            for (var frame : cause.getStackTrace()) {
                String type = frame.getClassName();
                if (type.equals(Gamepads.class.getName())) return ErrorCategory.INPUT;
                if (type.equals("studio.hardware.Registry") || type.startsWith("studio.hardware.Registry$"))
                    return ErrorCategory.HARDWARE_REGISTRATION;
                if (type.startsWith("studio.hardware.Virtual") || type.startsWith("studio.hardware.Optical"))
                    return phase == ErrorCategory.HARDWARE_REGISTRATION ? phase : ErrorCategory.HARDWARE_EXECUTION;
                if (type.startsWith("org.firstinspires.ftc.robotcore.internal.opmode.Telemetry")
                        || type.equals(DesktopServices.class.getName()) && frame.getMethodName().equals("refreshUserTelemetry"))
                    return ErrorCategory.TELEMETRY;
            }
        }
        return phase;
    }

    private void sensorInput(JsonObject request) {
        if (!request.has("inputs")) return;
        phase = ErrorCategory.INPUT;
        hardware.inputs(request.getAsJsonObject("inputs"));
    }

    private void applyInput(JsonObject request) {
        mode.gamepad1.copy(Gamepads.sample(request, "gamepad1"));
        mode.gamepad2.copy(Gamepads.sample(request, "gamepad2"));
    }

    private void callback(Runnable action) {
        mode.time = mode.getRuntime();
        try {
            threads.invoke(() -> {
                var before = services.latest();
                action.run();
                if (services.latest() == before) mode.telemetry.update();
                if (stage.equals("init_loop")) mode.internalPostInitLoop();
                if (stage.equals("loop")) mode.internalPostLoop();
            }, false);
            stage = "background";
            threads.check();
            if (services.stopping()) finish(true);
        } catch (ForceStopException terminated) {
            finish(false);
        }
    }

    String stage() { return stage; }
    TeamProject.Mode current() { return selected; }
    boolean unsafe() { return unsafe; }

    Map<String, Object> diagnostics() {
        return diagnostics(services == null ? null : services.latest());
    }

    // P1 recordings measured only the SDK executor. Validate every original diagnostic, including that field.
    void replaySchema(JsonObject expected, JsonObject actual) {
        if (!expected.has("actuators")) actual.remove("actuators");
        if (!expected.has("diagnostics") || !expected.get("diagnostics").isJsonObject()) return;
        var keys = expected.getAsJsonObject("diagnostics").keySet();
        if (!keys.equals(java.util.Set.of("controller", "thread", "config", "devices", "unsupportedCount",
                "telemetrySequence", "telemetryTime"))) return;
        var data = actual.getAsJsonObject("diagnostics");
        for (String field : List.of("current","lifecycle","duration","lastError","reloadRequired")) data.remove(field);
        data.addProperty("thread", services == null ? "NOT_APPLICABLE" : services.thread());
    }

    private Map<String, Object> diagnostics(DesktopServices.Publication publication) {
        var data = new LinkedHashMap<String,Object>();
        data.put("controller", state == State.IDLE ? "READY" : state.name());
        data.put("current", selected);
        data.put("lifecycle", state != State.INIT ? state.name() : services.waitingForStart()
                ? "WAITING_FOR_START" : "INITIALIZED");
        data.put("duration", startedAt < 0 ? 0.0 : (tick - startedAt) * DesktopPlatform.STEP_NS / 1e9);
        data.put("thread", unsafe ? "UNRESPONSIVE" : threads == null ? "NOT_APPLICABLE" :
                linearMode && services != null ? services.thread() : threads.status());
        data.put("config", config == null ? null : config.toString());
        data.put("devices", hardware == null ? List.of() : hardware.reports());
        data.put("unsupportedCount", hardware == null ? 0 : hardware.unsupportedCount());
        data.put("telemetrySequence", publication == null ? 0 : publication.sequence());
        data.put("telemetryTime", publication == null ? 0 : publication.seconds());
        data.put("lastError", lastError);
        data.put("reloadRequired", unsafe);
        return data;
    }

    Map<String, Object> snapshot() {
        var publication = services == null ? null : services.latest();
        var data = new LinkedHashMap<String, Object>();
        data.put("state", state);
        data.put("linear", linearMode);
        data.put("diagnostics", diagnostics(publication));
        data.put("tick", tick);
        data.put("time", DesktopPlatform.nanoTime() / 1e9);
        data.put("telemetry", publication == null ? List.of() : publication.lines());
        if (hardware != null) {
            data.put("hardware", hardware.snapshot());
            hardware.reportPartWiring(data);
            data.put("pose", hardware.pose());
        }
        return data;
    }

    // Preserve the original failure, including failures from cleanup. Never re-enter a failing callback.
    void abort(Throwable error) {
        String failedAt = stage;
        var category = errorCategory(error);
        if (active() || state == State.INITIALIZING) {
            try { finish(false); }
            catch (RuntimeException | Error cleanup) { if (cleanup != error) error.addSuppressed(cleanup); }
        } else if (hardware != null) hardware.stop();
        phase = category;
        stage = failedAt;
        state = State.ERROR;
        lastError = Main.detail(error, this);
    }

    private void finish(boolean notify) {
        state = State.STOPPING;
        stage = "stop";
        phase = ErrorCategory.OPMODE_EXECUTION;
        Throwable failure = null;
        try {
            if (services != null && mode instanceof LinearOpMode linear)
                threads.invoke(() -> services.stopLinear(linear), true);
            else if (services != null && notify) {
                mode.time = mode.getRuntime();
                threads.invoke(() -> {
                    var before = services.latest();
                    mode.stop();
                    if (services.latest() == before) mode.telemetry.update();
                }, true);
            }
        } catch (RuntimeException | Error error) {
            failure = error;
        } finally {
            if (services != null) services.seal();
            if (hardware != null) hardware.stop();
            if (threads != null) {
                try { threads.shutdown(); }
                catch (RuntimeException error) {
                    unsafe = true;
                    if (failure == null) failure = error;
                    else failure.addSuppressed(error);
                }
                try { threads.check(); }
                catch (RuntimeException error) {
                    if (failure == null) { failure = error; stage = "background"; }
                    else if (error != failure) failure.addSuppressed(error);
                }
            }
        }
        if (!unsafe && mode != null) {
            if (mode.gamepad1 != null) mode.gamepad1.reset();
            if (mode.gamepad2 != null) mode.gamepad2.reset();
            mode = null;
        }
        state = failure == null ? State.STOPPED : State.ERROR;
        if (failure instanceof RuntimeException runtime) throw runtime;
        if (failure instanceof Error error) throw error;
    }

    @Override public void close() {
        if (active()) finish(true);
        else if (hardware != null) hardware.stop();
    }
}
