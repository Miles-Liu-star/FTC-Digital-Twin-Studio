using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Only the background reader owns mutable mesh collections. No UI references
    // are stored in the completed task, and the same frozen geometry is reused.
    internal static class FieldAsset
    {
        const int Version = 1;
        internal const string Source = "05b35961c7df847741031f00fda73ddd068537f809e92a11b1cd59a94bcc8331";
        static readonly object gate = new object();
        static Task<Model3DGroup> shared;
        internal static string Stage { get; private set; }
        internal static string LogPath { get; private set; }
        internal static int Loads { get; private set; }
        static readonly Stopwatch clock = Stopwatch.StartNew();

        sealed class Index {
            public int version { get; set; }
            public string source { get; set; }
            public string generatedUtc { get; set; }
            public string config { get; set; }
            public string report { get; set; }
            public string boxes { get; set; }
            public string collision { get; set; }
            public float[][] palette { get; set; }
            public Module[] modules { get; set; }
        }
        sealed class Definition {
            public double[][] railBoundsMm { get; set; }
            public Structure[] structures { get; set; }
        }
        sealed class Structure {
            public int node { get; set; }
            public double[] centerMm { get; set; }
        }
        sealed class Module {
            public int[] nodes { get; set; }
            public string name { get; set; }
            public string sha256 { get; set; }
            public int size { get; set; }
            public int parts { get; set; }
            public int batches { get; set; }
            public int vertices { get; set; }
            public int triangles { get; set; }
        }

        internal static Task<Model3DGroup> Acquire(Action<string> progress)
        {
            lock (gate) {
                if (shared == null || shared.IsFaulted) {
                    Loads++;
                    shared = Task.Run(() => Read(progress));
                }
                return shared;
            }
        }

        static string Local(string name)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                ShellIdentity.Name, name);
        }

        internal static void Log(string text)
        {
            string line = String.Format("{0:O} +{1}ms [field t{2}] {3}", DateTime.Now,
                clock.ElapsedMilliseconds, Thread.CurrentThread.ManagedThreadId, text);
            try { Console.Error.WriteLine(line); } catch (IOException) { }
            lock (gate) {
                try {
                    if (LogPath == null) {
                        string dir = Environment.GetEnvironmentVariable("FTC_STUDIO_LOG_DIR");
                        if (String.IsNullOrEmpty(dir)) dir = Local("Logs");
                        try { Directory.CreateDirectory(dir); }
                        catch (Exception) { dir = Path.GetTempPath(); }
                        LogPath = Path.Combine(dir, "field-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log");
                    }
                    File.AppendAllText(LogPath, line + Environment.NewLine, Encoding.UTF8);
                } catch (Exception) { /* Logging must not become another startup failure. */ }
            }
        }

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        internal static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        static byte[] ReadFile(string file, int limit, bool text = false)
        {
            using (var stream = File.OpenRead(file)) {
                Check(stream.Length > 0 && stream.Length <= limit, Ui.Pick("文件大小异常 ", "Unexpected file size ") + file);
                using (var reader = new BinaryReader(stream)) {
                    byte[] data = reader.ReadBytes((int)stream.Length);
                    return text ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(data).Replace("\r\n","\n")) : data;
                }
            }
        }

        static byte[] Block(string root, string cache, Module m, out bool hit)
        {
            Check(Regex.IsMatch(m.name, @"\A[a-z0-9-]{1,36}\z") && m.size > 16 && m.size <= 2097152 &&
                Regex.IsMatch(m.sha256, @"\A[a-f0-9]{64}\z"), Ui.Pick("缓存索引无效", "Invalid cache index"));
            string path = Path.Combine(cache, m.name + ".mesh");
            hit = false;
            if (File.Exists(path)) {
                try {
                    byte[] saved = ReadFile(path, m.size);
                    Check(saved.Length == m.size && Hash(saved) == m.sha256, Ui.Pick("缓存校验失败", "Cache verification failed"));
                    hit = true;
                    return saved;
                } catch (InvalidDataException ex) { Log("Repair " + m.name + " " + ex); }
                  catch (IOException ex) { Log("Cache read " + ex); }
                  catch (UnauthorizedAccessException ex) { Log("Cache read " + ex); }
            }
            // Restore only this block. Bounded expansion protects against damaged archives.
            var bytes = new byte[m.size];
            using (var stream = File.OpenRead(Path.Combine(root, "visual", "runtime", m.name + ".mesh.gz")))
            using (var zip = new GZipStream(stream, CompressionMode.Decompress)) {
                int at = 0;
                while (at < bytes.Length) {
                    int read = zip.Read(bytes, at, bytes.Length-at);
                    if (read == 0) throw new EndOfStreamException(m.name);
                    at += read;
                }
                Check(zip.ReadByte() < 0 && Hash(bytes) == m.sha256, Ui.Pick("随附场地数据损坏 ", "Damaged bundled mesh ") + m.name);
            }
            // A read-only cache must not prevent loading a verified bundled module.
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                Directory.CreateDirectory(cache);
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            } catch (IOException ex) { Log("Cache write skipped " + ex); }
              catch (UnauthorizedAccessException ex) { Log("Cache write skipped " + ex); }
            finally {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) { Log("Temporary cache file " + ex); }
            }
            return bytes;
        }

        internal const int BatchVertices = 16384, BatchIndices = 60000;

        static Model3DGroup Decode(byte[] data, Module m, Material[] palette)
        {
            var group = new Model3DGroup();
            using (var r = new BinaryReader(new MemoryStream(data, false))) {
                Check(r.ReadUInt32() == 0x4d435446 && r.ReadInt32() == Version &&
                    r.ReadInt32() == m.parts && r.ReadInt32() == m.batches && m.batches > 0 &&
                    m.batches <= 128, Ui.Pick("模块版本或零件数量不符", "Module version or part count mismatch"));
                int vertices = 0, triangles = 0;
                for (int k = 0; k < m.batches; k++) {
                    int mat = r.ReadInt32(), count = r.ReadInt32(), length = r.ReadInt32();
                    Check(mat >= 0 && mat < palette.Length && count > 0 && count <= BatchVertices &&
                        length > 0 && length <= BatchIndices && length%3 == 0, Ui.Pick("网格超出批次限制", "Mesh exceeds batch limit"));
                    var points = new Point3DCollection(count);
                    var indices = new Int32Collection(length);
                    for (int i = 0; i < count; i++) {
                        float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
                        if (!(Math.Abs(x) <= 4 && Math.Abs(y) <= 2 && Math.Abs(z) <= 2))
                            throw new InvalidDataException(Ui.Pick("无效的 BIOBUZZ 顶点", "Invalid BIOBUZZ vertex"));
                        points.Add(new Point3D(x, -z, y));
                    }
                    for (int i = 0; i < length; i++) {
                        int index = r.ReadUInt16();
                        if (index >= count) throw new InvalidDataException(Ui.Pick("三角形索引越界", "Triangle index out of bounds"));
                        indices.Add(index);
                    }
                    points.Freeze();
                    indices.Freeze();
                    var mesh = new MeshGeometry3D { Positions=points, TriangleIndices=indices };
                    mesh.Freeze();
                    group.Children.Add(new GeometryModel3D(mesh, palette[mat]));
                    vertices += count;
                    triangles += length/3;
                }
                Check(r.BaseStream.Position == data.Length && vertices == m.vertices && triangles == m.triangles,
                    Ui.Pick("网格长度或三角面数量不符", "Invalid mesh length or triangle count"));
            }
            group.Freeze();
            return group;
        }

        // pack_field.py welds only within each CAD piece, then concatenates
        // contiguous vertex/index ranges by material. Split at disjoint ranges,
        // never by vertex proximity (neighboring Nectar surfaces nearly touch).
        internal sealed class Piece {
            internal int Module, Id;
            internal Point3D Center;
            internal double Radius, RailOuterX, RailTop;
            internal GeometryModel3D Mesh;
        }
        internal static Piece[] Pieces { get; private set; }

        static void Split(Module module, int slot, Model3DGroup source, Definition definition, List<Piece> pieces)
        {
            var remaining = definition.structures.Where(x => module.nodes.Contains(x.node))
                .ToDictionary(x => x.node, x => new Point3D(x.centerMm[0],x.centerMm[1],x.centerMm[2]));
            double radius = module.name == "nectar" ? 46.2 : 35.7;
            foreach (GeometryModel3D part in source.Children) {
                var mesh = (MeshGeometry3D)part.Geometry;
                var indices = mesh.TriangleIndices;
                int count = indices.Count;
                int[] suffix = new int[count+1];
                suffix[count] = mesh.Positions.Count;
                for (int i=count-1; i>=0; i--) suffix[i] = Math.Min(indices[i],suffix[i+1]);
                int first=0, start=0, high=-1;
                for (int i=0; i<count; i++) {
                    high = Math.Max(high,indices[i]);
                    if (i%3 != 2 || high >= suffix[i+1]) continue;
                    var shape = new MeshGeometry3D();
                    for (int j=first; j<=high; j++) shape.Positions.Add(mesh.Positions[j]);
                    for (int j=start; j<=i; j++) shape.TriangleIndices.Add(indices[j]-first);
                    var box = shape.Bounds;
                    var center = new Point3D((box.X+box.SizeX/2)*1000,(box.Y+box.SizeY/2)*1000,(box.Z+box.SizeZ/2)*1000);
                    var match = remaining.Single(x => (x.Value-center).Length < 2);
                    Check(shape.Positions.All(p => (new Point3D(p.X*1000,p.Y*1000,p.Z*1000)-match.Value).Length <= radius),
                        "Invalid game piece bounds");
                    var visual = new GeometryModel3D(shape,part.Material);
                    visual.Freeze();
                    pieces.Add(new Piece { Module=slot, Id=match.Key, Center=match.Value, Radius=radius, Mesh=visual,
                        RailOuterX=definition.railBoundsMm[match.Value.X<0 ? 0 : 1][0],
                        RailTop=definition.railBoundsMm[1][2] });
                    remaining.Remove(match.Key);
                    first=high+1;
                    start=i+1;
                }
            }
            Check(remaining.Count==0 && module.parts==module.nodes.Length,"Incomplete game piece module");
        }

        static Model3DGroup Read(Action<string> progress)
        {
            var timer = Stopwatch.StartNew();
            Action<string> stage = s => { Stage = s; Log(s); progress(s); };
            stage(Ui.Pick("检查场地资源", "Checking field"));
            var root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "assets", "fields", "biobuzz_2026_2027"));
            var config = Path.Combine(root, "config");
            var manifest = ReadFile(Path.Combine(config, "runtime_index.json"), 131072, true);
            var json = new JavaScriptSerializer();
            var index = json.Deserialize<Index>(Encoding.UTF8.GetString(manifest));
            Check(index.version == Version && index.source == Source && !String.IsNullOrEmpty(index.generatedUtc),
                Ui.Pick("场地版本或 STEP 标识不符", "Field version or STEP mismatch"));
            var configBytes = ReadFile(Path.Combine(config, "field_config.json"), 262144, true);
            Check(Hash(configBytes) == index.config &&
                  Hash(ReadFile(Path.Combine(config, "import_report.json"), 65536, true)) == index.report,
                  Ui.Pick("场地配置与缓存不匹配", "Field cache mismatch"));
            Check(index.modules.Length == 13 && index.modules.Sum(x => x.parts) == 993 &&
                index.modules.Select(x => x.name).Distinct().Count() == 13, Ui.Pick("装配不完整", "Incomplete assembly"));
            stage(Ui.Pick("校验独立碰撞资产", "Checking collision assets"));
            Check(Hash(ReadFile(Path.Combine(root, "collision", "boxes.json"), 524288, true)) == index.boxes &&
                Hash(ReadFile(Path.Combine(root, "collision", "field.glb"), 1048576)) == index.collision,
                Ui.Pick("碰撞文件校验失败", "Collision asset check failed"));
            var cacheBase = Environment.GetEnvironmentVariable("FTC_STUDIO_FIELD_CACHE");
            if (String.IsNullOrEmpty(cacheBase)) cacheBase = Local("FieldCache");
            var cache = Path.Combine(cacheBase, "v" + Version, Hash(manifest));
            stage(Ui.Pick("验证场地缓存", "Verifying field cache"));
            Log("Cache " + cache + " generated=" + index.generatedUtc);
            var palette = index.palette.Select(c => {
                var mat = new DiffuseMaterial(new SolidColorBrush(Color.FromScRgb(c[3],c[0],c[1],c[2])));
                mat.Freeze();
                return (Material)mat;
            }).ToArray();
            var scene = new Model3DGroup();
            var definition = json.Deserialize<Definition>(Encoding.UTF8.GetString(configBytes));
            var pieces = new List<Piece>();
            int hits = 0;
            foreach (var module in index.modules) {
                stage(Ui.Pick("载入网格 ", "Loading mesh ") + (scene.Children.Count+1) + "/" + index.modules.Length + " · " + module.name);
                bool hit;
                byte[] bytes = Block(root,cache,module,out hit);
                if (hit) hits++;
                var group = Decode(bytes,module,palette);
                if (module.name=="pollen" || module.name=="nectar")
                    Split(module,scene.Children.Count,group,definition,pieces);
                scene.Children.Add(group);
            }
            Check(pieces.Select(p=>p.Id).Distinct().Count()==56, "Invalid BIOBUZZ game piece IDs");
            Pieces=pieces.OrderBy(p=>p.Id).ToArray();
            scene.Freeze();
            Log("Decoded modules=" + scene.Children.Count + " hits=" + hits + " restored=" +
                (scene.Children.Count-hits) + " ms=" + timer.ElapsedMilliseconds + " managed=" + GC.GetTotalMemory(false));
            return scene;
        }
    }
}
