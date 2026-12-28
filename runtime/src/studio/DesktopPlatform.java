package studio;

import java.util.concurrent.*;

/** Platform operations used by the local SDK overlay. One simulation per JVM. */
public final class DesktopPlatform {
    static final long STEP_NS = 20_000_000L;
    private static volatile long nanos;

    private DesktopPlatform() {}

    // The Android ThreadPool uses LongSparseArray. Keep the SDK's own task and cancellation logic.
    public static final class Worker extends ThreadPoolExecutor {
        private volatile Thread thread;
        private volatile Throwable failure;

        Worker(String name) {
            super(1, 1, 0, TimeUnit.MILLISECONDS, new LinkedBlockingQueue<>());
            setThreadFactory(task -> {
                Thread t = new Thread(task, name);
                t.setDaemon(true);
                thread = t;
                return t;
            });
        }

        @Override public void execute(Runnable task) {
            super.execute(() -> {
                try { task.run(); }
                catch (Throwable error) { failure = error; }
            });
        }

        public String status() {
            Thread current = thread;
            return isTerminated() ? "TERMINATED" : current == null ? "NEW" : current.getState().name();
        }

        public void check() {
            if (failure != null) throw new IllegalStateException("SDK worker failed", failure);
        }

        public boolean waitingForStart() {
            Thread current = thread;
            if (current == null || current.getState() != Thread.State.WAITING) return false;
            for (var frame : current.getStackTrace())
                if (frame.getClassName().equals("com.qualcomm.robotcore.eventloop.opmode.LinearOpMode")
                        && frame.getMethodName().equals("waitForStart")) return true;
            return false;
        }
    }

    public static ExecutorService newSingleThreadExecutor(String name) { return new Worker(name); }
    // Windows can immediately reschedule a yielding SDK idle loop. Park briefly, still interruptible.
    public static void yield() { java.util.concurrent.locks.LockSupport.parkNanos(1_000_000L); }
    public static void logThreadLifeCycle(String name, Runnable task) { task.run(); }
    public static int println(int level, String tag, String text) {
        System.err.println(tag + " " + text);
        return text.length();
    }

    static void reset() { nanos = 0; }
    static void advance() { nanos += STEP_NS; }

    public static long nanoTime() { return nanos; }
    public static boolean isRevControlHub() { return false; }
    // Only the XML type constants are available. Android localized resources remain unavailable.
    public static android.app.Application getDefContext() { return null; }

    public static void setIdentityM(float[] matrix, int offset) {
        for (int i = 0; i < 16; i++) matrix[offset + i] = i % 5 == 0 ? 1f : 0f;
    }
}
