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
            current = new Session(args[1].isEmpty() ? null : Path.of(args[1]), args[2].isEmpty() ? null : Path.of(args[2]));
            try (var session = current) {
                switch (args[0]) {
                    case "list" -> out.println(process(session, "{\"cmd\":\"list\"}"));
                    case "serve" -> {
                        var commands = readCommands(session);
                        String line;
                        while ((line = commands.take()) != EOF) {
                            var deadline = watchdog.schedule(timeout, 20, TimeUnit.SECONDS);
                            try {
                                out.println(process(session, line));
                            } catch (Exception | Error error) {
                                out.println(report(error, session));
                            } finally {
                                deadline.cancel(false);
                            }
                            if (out.checkError()) break;
                            if (session.unsafe()) Runtime.getRuntime().halt(125);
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
        } catch (Exception | Error error) {
            out.println(report(error, current));
            failed = true;
        }
        // A misbehaving user thread must not keep the child process alive after the pipe closes.
        System.exit(failed ? 1 : 0);
    }

    private static final String EOF = new String();

    // Keep ordinary JSONL commands and responses serialized. An advisory interrupt can arrive while
    // a callback is blocked. It has no reply and cannot replace the subsequent STOP or RESET.
    private static java.util.concurrent.BlockingQueue<String> readCommands(Session session) {
        var commands = new java.util.concurrent.ArrayBlockingQueue<String>(16);
        var input = new Thread(() -> {
            var reader = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
            try {
                String line;
                while ((line = reader.readLine()) != null) {
                    if (line.equals("{\"signal\":\"interrupt\"}")) session.interruptCallback();
                    else commands.put(line);
                }
            } catch (IOException error) {
                error.printStackTrace(System.err);
            } catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            } finally {
                try { commands.put(EOF); }
                catch (InterruptedException interrupted) { Thread.currentThread().interrupt(); }
            }
        }, "studio-input");
        input.setDaemon(true);
        input.start();
        return commands;
    }

    static String process(Session session, String line) throws ReflectiveOperationException, IOException {
        boolean executed = false;
        boolean parsed = false;
        try {
            var request = JSON.fromJson(line, JsonObject.class);
            if (request == null) throw new IllegalArgumentException("Expected a JSON command object");
            parsed = true;
            var frame = session.execute(request);
            executed = true;
            if (request.has("expected")) {
                var actual = JSON.toJsonTree(frame).getAsJsonObject();
                var expected = request.getAsJsonObject("expected");
                session.replaySchema(expected, actual);
                if (!expected.equals(actual)) {
                    var keys = new java.util.LinkedHashSet<>(expected.keySet());
                    keys.addAll(actual.keySet());
                    keys.removeIf(key -> java.util.Objects.equals(expected.get(key), actual.get(key)));
                    throw new IllegalStateException("Replay mismatch in " + request.get("cmd")
                            + " at tick " + frame.get("tick") + " for " + keys);
                }
            }
            return JSON.toJson(frame);
        } catch (ReflectiveOperationException | IOException | RuntimeException | Error error) {
            if (executed || !parsed) session.abort(error);
            throw error;
        }
    }

    static Map<String,Object> detail(Throwable error, Session session) {
        Throwable cause = error;
        var seen = java.util.Collections.newSetFromMap(new java.util.IdentityHashMap<Throwable,Boolean>());
        while (cause.getCause() != null && seen.add(cause)) cause = cause.getCause();
        String text = error == cause ? cause.toString() : error + " — " + cause;
        for (var frame : cause.getStackTrace()) {
            if (frame.getClassName().startsWith("org.firstinspires.ftc.teamcode.")) {
                text += " at " + frame;
                break;
            }
        }
        var trace = new StringWriter();
        error.printStackTrace(new PrintWriter(trace));
        var detail = new java.util.LinkedHashMap<String,Object>();
        detail.put("error", text);
        detail.put("errorType", cause.getClass().getName());
        detail.put("stage", session == null ? "startup" : session.stage());
        detail.put("opMode", session == null ? null : session.current());
        detail.put("stackTrace", trace.toString());
        detail.put("errorCategory", session == null ? Session.ErrorCategory.RUNTIME_INITIALIZATION : session.errorCategory(error));
        return detail;
    }

    static String report(Throwable error, Session session) {
        error.printStackTrace(System.err);
        var reply = new java.util.LinkedHashMap<String,Object>();
        if (session != null) reply.putAll(session.snapshot());
        reply.putAll(detail(error, session));
        if (error instanceof Session.Rejected) reply.put("rejected", true);
        else reply.put("state", "ERROR");
        return JSON.toJson(reply);
    }
}
