import org.objectweb.asm.ClassReader;
import org.objectweb.asm.ClassVisitor;
import org.objectweb.asm.ClassWriter;
import org.objectweb.asm.MethodVisitor;
import org.objectweb.asm.Opcodes;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.jar.JarFile;

/**
 * Build a desktop overlay from the locally installed SDK. Keep both the SDK archives and
 * TeamCode untouched. Redirect selected platform calls and expose a desktop Pinpoint pose alias.
 */
public final class SdkAdapter {
    private static final String CORE = "com/qualcomm/robotcore/";

    public static void main(String[] args) throws IOException {
        try (var jar = new JarFile(args[0])) {
            Path output = Path.of(args[1]);
            adapt(jar, output, CORE + "eventloop/opmode/OpMode", "java/lang/System", "nanoTime", "()J");
            adapt(jar, output, CORE + "eventloop/opmode/LinearOpMode", "java/lang/Thread", "yield", "()V");
            adapt(jar, output, CORE + "eventloop/opmode/OpModeInternal", CORE + "util/ThreadPool",
                    "newSingleThreadExecutor", "(Ljava/lang/String;)Ljava/util/concurrent/ExecutorService;",
                    "logThreadLifeCycle", "(Ljava/lang/String;Ljava/lang/Runnable;)V");
            adapt(jar, output, CORE + "util/RobotLog", "android/util/Log", "println",
                    "(ILjava/lang/String;Ljava/lang/String;)I");
            adapt(jar, output, CORE + "util/ElapsedTime", "java/lang/System", "nanoTime", "()J");
            adapt(jar, output, CORE + "hardware/HardwareMap", CORE + "util/Device", "isRevControlHub", "()Z");
            // SDK XML device configuration loads the built-in enum even without an Android UI.
            adapt(jar, output, CORE + "hardware/configuration/BuiltInConfigurationType",
                    "org/firstinspires/ftc/robotcore/internal/system/AppUtil", "getDefContext", "()Landroid/app/Application;");
            adapt(jar, output, "org/firstinspires/ftc/robotcore/external/matrices/OpenGLMatrix",
                    "android/opengl/Matrix", "setIdentityM", "([FI)V");
        }
        try (var hardware = new JarFile(args[2])) {
            addPoseAlias(hardware, Path.of(args[1]));
        }
    }

    // Hardware 12 calls this getPosition(). Delegate to the same SDK cache.
    private static void addPoseAlias(JarFile hardware, Path output) throws IOException {
        String driver = "com/qualcomm/hardware/gobilda/GoBildaPinpointDriver";
        String signature = "()Lorg/firstinspires/ftc/robotcore/external/navigation/Pose2D;";
        String entry = driver + ".class";
        try (var in = hardware.getInputStream(hardware.getJarEntry(entry))) {
            var reader = new ClassReader(in);
            var writer = new ClassWriter(reader, 0);
            reader.accept(new ClassVisitor(Opcodes.ASM9, writer) {
                @Override public void visitEnd() {
                    var method = visitMethod(Opcodes.ACC_PUBLIC, "getPose", signature, null, null);
                    method.visitCode();
                    method.visitVarInsn(Opcodes.ALOAD, 0);
                    method.visitMethodInsn(Opcodes.INVOKEVIRTUAL, driver, "getPosition", signature, false);
                    method.visitInsn(Opcodes.ARETURN);
                    method.visitMaxs(1, 1);
                    method.visitEnd();
                    super.visitEnd();
                }
            }, 0);
            var file = output.resolve(entry);
            Files.createDirectories(file.getParent());
            Files.write(file, writer.toByteArray());
        }
    }

    private static void adapt(JarFile jar, Path output, String target, String owner, String... signatures) throws IOException {
        String entry = target + ".class";
        ClassReader reader;
        try (var in = jar.getInputStream(jar.getJarEntry(entry))) {
            reader = new ClassReader(in);
        }
        var writer = new ClassWriter(reader, 0);
        var adapter = new ClassVisitor(Opcodes.ASM9, writer) {
            final java.util.Set<String> missing = new java.util.HashSet<>();
            { for (int i = 0; i < signatures.length; i += 2) missing.add(signatures[i] + signatures[i+1]); }

            @Override public MethodVisitor visitMethod(int flags, String name, String desc,
                                                       String signature, String[] exceptions) {
                return new MethodVisitor(api, super.visitMethod(flags, name, desc, signature, exceptions)) {
                    @Override public void visitMethodInsn(int op, String type, String name,
                                                         String desc, boolean isInterface) {
                        if (op == Opcodes.INVOKESTATIC && type.equals(owner)) {
                            for (int i = 0; i < signatures.length; i += 2) {
                                if (name.equals(signatures[i]) && desc.equals(signatures[i + 1])) {
                                    type = "studio/DesktopPlatform";
                                    missing.remove(name + desc);
                                    break;
                                }
                            }
                        }
                        super.visitMethodInsn(op, type, name, desc, isInterface);
                    }
                };
            }
        };
        reader.accept(adapter, 0);
        if (!adapter.missing.isEmpty()) {
            throw new IOException("Unsupported SDK: missing " + adapter.missing + " in " + target);
        }
        Path file = output.resolve(entry);
        Files.createDirectories(file.getParent());
        Files.write(file, writer.toByteArray());
    }
}
