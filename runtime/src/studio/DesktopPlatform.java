package studio;

/** Platform operations used by the local SDK overlay. One simulation per JVM. */
public final class DesktopPlatform {
    static final long STEP_NS = 20_000_000L;
    private static volatile long nanos;

    private DesktopPlatform() {}

    static void reset() { nanos = 0; }
    static void advance() { nanos += STEP_NS; }

    public static long nanoTime() { return nanos; }
    public static boolean isRevControlHub() { return false; }

    public static void setIdentityM(float[] matrix, int offset) {
        for (int i = 0; i < 16; i++) matrix[offset + i] = i % 5 == 0 ? 1f : 0f;
    }
}
