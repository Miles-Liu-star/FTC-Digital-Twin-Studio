package studio;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonObject;
import com.google.gson.Strictness;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;

/** UTF-8 JSON lines for the desktop and headless runs. TeamCode console output goes to stderr. */
public final class Main {
    static final Gson JSON = new GsonBuilder().setStrictness(Strictness.STRICT)
            .disableHtmlEscaping().serializeNulls().create();

    public static void main(String[] args) {
        Locale.setDefault(Locale.ROOT);
        var out = new PrintWriter(System.out, true, StandardCharsets.UTF_8);
        System.setOut(System.err);
        boolean failed = false;
        // A blocking callback cannot advance simulated time. Guard the isolated JVM, including
        // headless runs. Never expire while waiting for the next command from a paused client.
        var watchdog = new ScheduledThreadPoolExecutor(1, task -> {
            var worker = new Thread(task, "studio-watchdog");
            worker.setDaemon(true);
            return worker;
        });
        watchdog.setRemoveOnCancelPolicy(true);
        Runnable timeout = () -> {
            out.println(JSON.toJson(Map.of("state", "ERROR", "errorCategory", Session.ErrorCategory.OPMODE_EXECUTION, "error",
                    "OpMode timed out. Avoid blocking callbacks and waits on simulation time.")));
            Runtime.getRuntime().halt(124);
        };
        Session current = null;
        try {
            if (args.length < 3) throw new IllegalArgumentException("Expected serve|list|replay <project> <config> [input.jsonl]");
            current = new Session(Path.of(args[1]), Path.of(args[2]));
            try (var session = current) {
                switch (args[0]) {
                    case "list" -> out.println(process(session, "{\"cmd\":\"list\"}"));
                    case "serve" -> {
                        var reader = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
                        String line;
                        while ((line = reader.readLine()) != null) {
                            var deadline = watchdog.schedule(timeout, 20, TimeUnit.SECONDS);
                            try {
                                out.println(process(session, line));
                            } catch (Exception | LinkageError | AssertionError error) {
                                out.println(report(error, session));
                            } finally {
                                deadline.cancel(false);
                            }
                            if (out.checkError()) break;
                        }
                    }
                    case "replay" -> {
                        try (var reader = Files.newBufferedReader(Path.of(args[3]))) {
                            String line;
                            while ((line = reader.readLine()) != null) {
                                if (line.isBlank()) continue;
                                var deadline = watchdog.schedule(timeout, 20, TimeUnit.SECONDS);
                                out.println(process(session, line));
                                deadline.cancel(false);
                            }
                        }
                    }
                    default -> throw new IllegalArgumentException("Unknown mode " + args[0]);
                }
                watchdog.schedule(timeout, 20, TimeUnit.SECONDS);
            }
        } catch (Exception | LinkageError | AssertionError error) {
            out.println(report(error, current));
            failed = true;
        }
        // A misbehaving user thread must not keep the child process alive after the pipe closes.
        System.exit(failed ? 1 : 0);
    }

    static String process(Session session, String line) throws ReflectiveOperationException, IOException {
        try {
            var request = JSON.fromJson(line, JsonObject.class);
            if (request == null) throw new IllegalArgumentException("Expected a JSON command object");
            var frame = session.execute(request);
            if (request.has("expected")) {
                var actual = JSON.toJsonTree(frame).getAsJsonObject();
                var expected = request.getAsJsonObject("expected");
                if (!expected.equals(actual)) {
                    var keys = new java.util.LinkedHashSet<>(expected.keySet());
                    keys.addAll(actual.keySet());
                    keys.removeIf(key -> java.util.Objects.equals(expected.get(key), actual.get(key)));
                    throw new IllegalStateException("Replay mismatch in " + request.get("cmd")
                            + " at tick " + frame.get("tick") + " for " + keys);
                }
            }
            return JSON.toJson(frame);
        } catch (ReflectiveOperationException | IOException | RuntimeException | LinkageError | AssertionError error) {
            session.abort();
            throw error;
        }
    }

    private static String report(Throwable error, Session session) {
        error.printStackTrace(System.err);
        Throwable cause = error;
        while (cause.getCause() != null && cause != cause.getCause()) cause = cause.getCause();
        String text = error == cause ? cause.toString() : error + " — " + cause;
        for (var frame : cause.getStackTrace()) {
            if (frame.getClassName().startsWith("org.firstinspires.ftc.teamcode.")) {
                text += " at " + frame;
                break;
            }
        }
        var diagnostic = new java.util.LinkedHashMap<String, Object>();
        if (session != null) diagnostic.putAll(session.diagnostics());
        diagnostic.put("controller", "ERROR");
        var category = session == null ? Session.ErrorCategory.RUNTIME_INITIALIZATION : session.errorCategory(error);
        return JSON.toJson(Map.of("state", "ERROR", "error", text, "errorCategory", category, "diagnostics", diagnostic));
    }
}
