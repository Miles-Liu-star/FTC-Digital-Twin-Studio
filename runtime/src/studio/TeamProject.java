package studio;

import com.qualcomm.robotcore.eventloop.opmode.*;
import com.sun.source.tree.*;
import com.sun.source.util.JavacTask;

import javax.lang.model.element.Modifier;
import javax.tools.*;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.*;
import java.util.stream.Collectors;

/** Discover source declarations without executing code. Compile just the selected dependency tree. */
final class TeamProject {
    record Mode(String className, String name, String kind, String group, boolean supported, String reason) {}
    private record Source(Mode mode, JavaFileObject file) {}

    private final JavaCompiler compiler = ToolProvider.getSystemJavaCompiler();
    private final Path sourceRoot;
    private final Map<String, Source> sources = new TreeMap<>();

    TeamProject(Path root) throws IOException {
        if (compiler == null) throw new IllegalStateException("Studio requires a full JDK with javac.");
        Path main = Path.of("src", "main", "java");
        sourceRoot = List.of(root.resolve("TeamCode").resolve(main), root.resolve(main))
                .stream().filter(Files::isDirectory).findFirst()
                .orElseThrow(() -> new IOException("Cannot find TeamCode/src/main/java under " + root));

        try (var walk = Files.walk(sourceRoot);
             var files = compiler.getStandardFileManager(null, Locale.ROOT, StandardCharsets.UTF_8)) {
            var paths = walk.filter(p -> p.toString().endsWith(".java") && Files.isRegularFile(p)).sorted().toList();
            if (paths.isEmpty()) throw new IOException("No Java sources under " + sourceRoot);
            // A syntax error in an unrelated file should not prevent loading other OpModes.
            var task = (JavacTask) compiler.getTask(null, files, diagnostic -> {}, List.of("-proc:none"),
                    null, files.getJavaFileObjectsFromPaths(paths));
            for (var unit : task.parse()) {
                for (Tree declaration : unit.getTypeDecls()) {
                    if (declaration instanceof ClassTree type) discover(unit, type);
                }
            }
        }
    }

    private static String simpleName(Tree tree) {
        String value = tree.toString();
        return value.substring(value.lastIndexOf('.') + 1);
    }

    private void discover(CompilationUnitTree unit, ClassTree type) {
        var flags = type.getModifiers().getFlags();
        if (!flags.contains(Modifier.PUBLIC) || flags.contains(Modifier.ABSTRACT)) return;
        String kind = null;
        String group = "";
        String name = type.getSimpleName().toString();
        for (var annotation : type.getModifiers().getAnnotations()) {
            String key = simpleName(annotation.getAnnotationType());
            if (key.equals("Disabled")) return;
            if (!key.equals("TeleOp") && !key.equals("Autonomous")) continue;
            kind = key;
            for (var arg : annotation.getArguments()) {
                if (!(arg instanceof AssignmentTree a) || !(a.getExpression() instanceof LiteralTree literal)
                        || !(literal.getValue() instanceof String label) || label.isBlank()) continue;
                if (a.getVariable().toString().equals("name")) name = label;
                if (a.getVariable().toString().equals("group")) group = label.trim();
            }
        }
        if (kind == null) return;
        String id = (unit.getPackageName() == null ? "" : unit.getPackageName() + ".") + type.getSimpleName();
        var mode = new Mode(id, name, kind, group, true, "");
        if (sources.putIfAbsent(id, new Source(mode, unit.getSourceFile())) != null)
            throw new IllegalArgumentException("Duplicate OpMode class " + id);
    }

    List<Mode> modes() {
        var result = new ArrayList<>(sources.values().stream().map(Source::mode).toList());
        var probe = studio.diagnostics.TelemetryProbe.class;
        result.add(new Mode(probe.getName(), probe.getAnnotation(TeleOp.class).name(), "Diagnostics", "Test", true, ""));
        return result;
    }

    OpMode load(String id) throws ReflectiveOperationException, IOException {
        Source source = sources.get(id);
        if (source == null) throw new IllegalArgumentException("Unknown OpMode " + id);
        if (!source.mode.supported) throw new IllegalArgumentException(source.mode.reason);

        var diagnostics = new DiagnosticCollector<JavaFileObject>();
        var loader = new TeamLoader();
        try (var files = compiler.getStandardFileManager(diagnostics, Locale.ROOT, StandardCharsets.UTF_8)) {
            files.setLocationFromPaths(StandardLocation.SOURCE_PATH, List.of(sourceRoot));
            var outputs = new ForwardingJavaFileManager<>(files) {
                @Override public JavaFileObject getJavaFileForOutput(Location location, String name,
                        JavaFileObject.Kind kind, FileObject sibling) {
                    var bytes = new ByteArrayOutputStream();
                    loader.classes.put(name, bytes);
                    return new SimpleJavaFileObject(URI.create("mem:///" + name.replace('.', '/') + kind.extension), kind) {
                        @Override public OutputStream openOutputStream() { return bytes; }
                    };
                }
            };
            var options = List.of("-proc:none", "-implicit:class", "-encoding", "UTF-8",
                    "-classpath", System.getProperty("java.class.path"));
            var task = compiler.getTask(null, outputs, diagnostics, options, null, List.of(source.file));
            if (!task.call()) {
                String errors = diagnostics.getDiagnostics().stream()
                        .filter(d -> d.getKind() == Diagnostic.Kind.ERROR).limit(5)
                        .map(d -> (d.getSource() == null ? id : Path.of(d.getSource().toUri()).getFileName())
                                + ":" + d.getLineNumber() + " " + d.getMessage(Locale.ROOT))
                        .collect(Collectors.joining("\n"));
                throw new IllegalArgumentException("Cannot compile " + id + "\n" + errors);
            }
        }
        Class<?> type = loader.loadClass(id);
        if (type.getClassLoader() != loader || !OpMode.class.isAssignableFrom(type)
                || type.isAnnotationPresent(Disabled.class)
                || (!type.isAnnotationPresent(TeleOp.class) && !type.isAnnotationPresent(Autonomous.class))) {
            throw new IllegalArgumentException("Expected an enabled FTC OpMode: " + id);
        }
        return type.asSubclass(OpMode.class).getConstructor().newInstance();
    }

    /** A new loader per init prevents static fields in one TeamCode run leaking into the next. */
    private static final class TeamLoader extends ClassLoader {
        final Map<String, ByteArrayOutputStream> classes = new HashMap<>();

        @Override protected Class<?> findClass(String name) throws ClassNotFoundException {
            var out = classes.remove(name);
            if (out == null) throw new ClassNotFoundException(name);
            byte[] bytes = out.toByteArray();
            return defineClass(name, bytes, 0, bytes.length);
        }
    }
}
