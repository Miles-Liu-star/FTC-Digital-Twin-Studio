package studio;

import com.qualcomm.robotcore.eventloop.opmode.*;
import com.sun.source.tree.*;
import com.sun.source.util.JavacTask;

import java.lang.reflect.Modifier;
import org.firstinspires.ftc.robotcore.internal.opmode.OpModeMeta;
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

/** Parse candidates, then inspect the actual compiled SDK annotations without initializing user classes. */
final class TeamProject {
    record Mode(String className, String name, String kind, String group, boolean supported, String reason) {}
    private record Candidate(String id, JavaFileObject file) {}
    private record Source(Mode mode, Map<String, ByteArrayOutputStream> classes) {}
    private Map<Path, byte[]> revision;

    private final JavaCompiler compiler = ToolProvider.getSystemJavaCompiler();
    private final Path sourceRoot;
    private final Map<String, Source> sources = new TreeMap<>();

    TeamProject(Path root) throws IOException {
        if (compiler == null) throw new IllegalStateException("Studio requires a full JDK with javac.");
        Path main = Path.of("src", "main", "java");
        sourceRoot = List.of(root.resolve("TeamCode").resolve(main), root.resolve(main))
                .stream().filter(Files::isDirectory).findFirst()
                .orElseThrow(() -> new IOException("Cannot find TeamCode/src/main/java under " + root));

        refresh();
    }

    void refresh() throws IOException {
        var next = new TreeMap<Path, byte[]>();
        try (var walk = Files.walk(sourceRoot)) {
            for (var path : walk.filter(p -> p.toString().endsWith(".java") && Files.isRegularFile(p)).toList())
                next.put(path, Files.readAllBytes(path));
        }
        if (revision != null && revision.size() == next.size() && next.entrySet().stream()
                .allMatch(e -> Arrays.equals(e.getValue(), revision.get(e.getKey())))) return;
        revision = null;
        sources.clear();
        var candidates = new TreeMap<String,Candidate>();
        if (!next.isEmpty()) try (var files = compiler.getStandardFileManager(null, Locale.ROOT, StandardCharsets.UTF_8)) {
            // A syntax error in an unrelated file should not prevent loading other OpModes.
            var task = (JavacTask) compiler.getTask(null, files, diagnostic -> {}, List.of("-proc:none"),
                    null, files.getJavaFileObjectsFromPaths(next.keySet()));
            for (var unit : task.parse()) {
                for (Tree declaration : unit.getTypeDecls()) {
                    if (declaration instanceof ClassTree type) discover(unit.getSourceFile(), unit.getPackageName() == null ? "" : unit.getPackageName() + ".", type, candidates);
                }
            }
        }
        var files = candidates.values().stream().map(Candidate::file).distinct().toList();
        if (!files.isEmpty()) {
            try {
                var compiled = compile(files);
                for (var c : candidates.values()) inspect(c, compiled);
            } catch (IllegalArgumentException badBatch) {
                // A broken dependency must not suppress unrelated, runnable programs.
                for (var file : files) {
                    var group = candidates.values().stream().filter(c -> c.file.equals(file)).toList();
                    try {
                        var compiled = compile(List.of(file));
                        for (var c : group) inspect(c, compiled);
                    } catch (IllegalArgumentException failure) {
                        for (var c : group) invalid(c, failure.getMessage());
                    }
                }
            }
        }
        var names = new HashSet<String>();
        names.add(studio.diagnostics.TelemetryProbe.class.getAnnotation(TeleOp.class).name());
        sources.replaceAll((id, source) -> {
            var m = source.mode;
            if (!m.supported || names.add(m.name)) return source;
            // SDK AnnotatedOpModeClassFilter.resolveDuplicateName. Use binary-name order for stability.
            String fallback = m.name + "-" + id.substring(Math.max(id.lastIndexOf('.'), id.lastIndexOf('$')) + 1);
            boolean resolved = names.add(fallback);
            return new Source(new Mode(id, resolved ? fallback : m.name, m.kind, m.group, resolved,
                    "Duplicate OpMode name: " + m.name + (resolved ? "" : " and " + fallback)), source.classes);
        });
        revision = next;
    }

    private void discover(JavaFileObject file, String prefix, ClassTree type, Map<String,Candidate> candidates) {
        String id = prefix + type.getSimpleName();
        for (var annotation : type.getModifiers().getAnnotations()) {
            String key = annotation.getAnnotationType().toString();
            key = key.substring(key.lastIndexOf('.') + 1);
            if (!Set.of("Autonomous", "TeleOp", "Utility").contains(key)) continue;
            var c = new Candidate(id, file);
            if (candidates.putIfAbsent(id, c) != null) invalid(c, "Duplicate OpMode class " + id);
            break;
        }
        for (var member : type.getMembers())
            if (member instanceof ClassTree child) discover(file, id + "$", child, candidates);
    }

    private void invalid(Candidate c, String reason) {
        sources.putIfAbsent(c.id, new Source(new Mode(c.id, c.id.substring(c.id.lastIndexOf('.') + 1),
                "Invalid", "", false, reason), Map.of()));
    }

    private void inspect(Candidate c, Map<String,ByteArrayOutputStream> compiled) {
        if (sources.containsKey(c.id)) return;
        try {
            var loader = new TeamLoader(compiled);
            Class<?> type = Class.forName(c.id, false, loader);
            if (type.getClassLoader() != loader) { invalid(c, "Class conflicts with runtime " + c.id); return; }
            if (type.isAnnotationPresent(Disabled.class)) return;
            var tele = type.getAnnotation(TeleOp.class);
            var auto = type.getAnnotation(Autonomous.class);
            var utility = type.getAnnotation(Utility.class);
            int count = (tele == null ? 0 : 1) + (auto == null ? 0 : 1) + (utility == null ? 0 : 1);
            if (count == 0) return; // unrelated annotation with the same simple name
            if (count != 1) { invalid(c, "Conflicting FTC annotations"); return; }
            int flags = type.getModifiers();
            if (!OpMode.class.isAssignableFrom(type) || !Modifier.isPublic(flags) || Modifier.isAbstract(flags)
                    || type.isMemberClass() && !Modifier.isStatic(flags)) {
                invalid(c, "Expected a public concrete FTC OpMode, top-level or static"); return;
            }
            type.getConstructor();
            String name = tele != null ? tele.name() : auto != null ? auto.name() : utility.name();
            if (name.trim().isEmpty()) name = type.getSimpleName();
            if (!OpModeMeta.nameIsLegalForOpMode(name, false)) { invalid(c, "Illegal FTC name " + name); return; }
            String group = tele != null ? tele.group() : auto != null ? auto.group() : "";
            String kind = tele != null ? "TeleOp" : auto != null ? "Autonomous" : "Utility";
            sources.put(c.id, new Source(new Mode(c.id, name, kind, group, true, ""), compiled));
        } catch (ReflectiveOperationException | RuntimeException | LinkageError failure) {
            invalid(c, failure.toString());
        }
    }

    List<Mode> modes() {
        var result = new ArrayList<>(sources.values().stream().map(Source::mode).toList());
        var probe = studio.diagnostics.TelemetryProbe.class;
        result.add(new Mode(probe.getName(), probe.getAnnotation(TeleOp.class).name(), "Diagnostics", "Test", true, ""));
        return result;
    }

    Mode resolve(String id) {
        return modes().stream().filter(m -> m.className.equals(id)).findFirst()
                .orElseThrow(() -> new IllegalArgumentException("Unknown OpMode " + id));
    }

    OpMode load(String id) throws ReflectiveOperationException {
        Source source = sources.get(id);
        if (source == null) throw new IllegalArgumentException("Unknown OpMode " + id);
        if (!source.mode.supported) throw new IllegalArgumentException(source.mode.reason);
        return new TeamLoader(source.classes).loadClass(id).asSubclass(OpMode.class).getConstructor().newInstance();
    }

    private Map<String,ByteArrayOutputStream> compile(List<JavaFileObject> inputs) throws IOException {
        var diagnostics = new DiagnosticCollector<JavaFileObject>();
        var classes = new HashMap<String,ByteArrayOutputStream>();
        try (var files = compiler.getStandardFileManager(diagnostics, Locale.ROOT, StandardCharsets.UTF_8)) {
            files.setLocationFromPaths(StandardLocation.SOURCE_PATH, List.of(sourceRoot));
            var outputs = new ForwardingJavaFileManager<>(files) {
                @Override public JavaFileObject getJavaFileForOutput(Location location, String name,
                        JavaFileObject.Kind kind, FileObject sibling) {
                    var bytes = new ByteArrayOutputStream();
                    classes.put(name, bytes);
                    return new SimpleJavaFileObject(URI.create("mem:///" + name.replace('.', '/') + kind.extension), kind) {
                        @Override public OutputStream openOutputStream() { return bytes; }
                    };
                }
            };
            var options = List.of("-proc:none", "-implicit:class", "-encoding", "UTF-8",
                    "-classpath", System.getProperty("java.class.path"));
            var task = compiler.getTask(null, outputs, diagnostics, options, null, inputs);
            if (!task.call()) {
                String errors = diagnostics.getDiagnostics().stream()
                        .filter(d -> d.getKind() == Diagnostic.Kind.ERROR).limit(5)
                        .map(d -> (d.getSource() == null ? "TeamCode" : Path.of(d.getSource().toUri()).getFileName())
                                + ":" + d.getLineNumber() + " " + d.getMessage(Locale.ROOT))
                        .collect(Collectors.joining("\n"));
                throw new IllegalArgumentException("Cannot compile " + inputs.get(0).getName() + "\n" + errors);
            }
        }
        return classes;
    }

    /** A new loader per init prevents static fields in one TeamCode run leaking into the next. */
    private static final class TeamLoader extends ClassLoader {
        final Map<String, ByteArrayOutputStream> classes;
        TeamLoader(Map<String,ByteArrayOutputStream> classes) { this.classes = classes; }

        @Override protected Class<?> findClass(String name) throws ClassNotFoundException {
            var out = classes.get(name);
            if (out == null) throw new ClassNotFoundException(name);
            byte[] bytes = out.toByteArray();
            return defineClass(name, bytes, 0, bytes.length);
        }
    }
}
