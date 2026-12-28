package studio;

import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicReference;

/** One thread group per INIT. Ordinary child threads inherit it from callbacks and the SDK worker. */
final class RunThreads extends ThreadGroup {
    private final AtomicReference<IllegalStateException> failure = new AtomicReference<>();
    private volatile Thread callback;
    private volatile boolean interruptible;
    private final ExecutorService executor = Executors.newSingleThreadExecutor(task -> {
        callback = new Thread(this, task, "Studio-OpMode");
        callback.setDaemon(true);
        return callback;
    });

    RunThreads() { super("Studio-TeamCode"); }

    @Override public void uncaughtException(Thread thread, Throwable error) {
        var next = new IllegalStateException("Uncaught on " + thread.getName(), error);
        if (!failure.compareAndSet(null, next)) failure.get().addSuppressed(next);
    }

    void check() {
        var error = failure.get();
        if (error != null) throw error;
    }

    synchronized void interruptCallback() {
        if (interruptible) callback.interrupt();
    }

    String status() {
        if (callback == null) return "NEW";
        if (!callback.isAlive()) return "TERMINATED";
        return interruptible ? callback.getState().name() : "IDLE";
    }

    void invoke(Runnable action, boolean stopping) {
        Future<?> task = executor.submit(() -> {
            synchronized (this) { interruptible = !stopping; }
            try { action.run(); }
            finally { synchronized (this) { interruptible = false; } }
        });
        try {
            task.get(stopping ? 650 : 5000, TimeUnit.MILLISECONDS);
        } catch (ExecutionException wrapped) {
            Throwable cause = wrapped.getCause();
            if (cause instanceof RuntimeException error) throw error;
            if (cause instanceof Error error) throw error;
            throw new IllegalStateException(cause);
        } catch (TimeoutException timeout) {
            var error = new IllegalStateException("OpMode callback timeout: " + callback.getName(), timeout);
            error.setStackTrace(callback.getStackTrace());
            task.cancel(true);
            throw error;
        } catch (InterruptedException interrupted) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException("Command interrupted", interrupted);
        }
    }

    // Re-enumerate after joining parents so a child created during finally cannot escape.
    @SuppressWarnings("removal")
    void shutdown() {
        executor.shutdownNow();
        long end = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(300);
        for (;;) {
            var threads = new Thread[Math.max(8, activeCount() * 2 + 2)];
            int n = enumerate(threads);
            if (n == 0) {
                // On JDK 17 the parent otherwise retains every completed group.
                destroy();
                return;
            }
            for (int i = 0; i < n; i++) threads[i].interrupt();
            for (int i = 0; i < n; i++) {
                var thread = threads[i];
                if (!thread.isAlive()) continue;
                if (System.nanoTime() >= end) {
                    var error = new IllegalStateException("Thread did not terminate: " + thread.getName()
                            + ". Reload the runtime before continuing.");
                    error.setStackTrace(thread.getStackTrace());
                    throw error;
                }
                try { thread.join(10); }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                    throw new IllegalStateException("Interrupted during cleanup", interrupted);
                }
            }
        }
    }
}
