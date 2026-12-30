using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Immutable, content-addressed mesh in metres. The portable representation
    // is independent of WPF and never contains external paths or executable types.
    internal sealed class CadMesh
    {
        internal const int Limit = 96*1024*1024;
        internal readonly byte[] Bytes;
        internal readonly string Key;
        internal readonly List<MeshGeometry3D> Batches = new List<MeshGeometry3D>();
        internal readonly long Cost;
        static readonly Dictionary<string,WeakReference> cache = new Dictionary<string,WeakReference>();

        internal static void Budget(long bytes)
        {
            RobotModel.Require(bytes >= 0 && bytes <= Limit, Ui.Pick(
                "模型超过 96 MiB 渲染预算，请简化网格或拆分装配。",
                "Model exceeds 96 MiB rendering budget. Simplify the mesh or split the assembly."));
        }

        // Account for retained data, WPF doubles, generated normals, temporary
        // index remapping and composition copies. Charge instanced draws too.
        internal static long Estimate(long vertices, long indices)
        {
            return 4096 + vertices*128 + indices*16;
        }

        internal static void CheckPoint(Point3D p)
        {
            if (!(Math.Abs(p.X)<=1e5 && Math.Abs(p.Y)<=1e5 && Math.Abs(p.Z)<=1e5))
                throw new InvalidDataException(Ui.Pick("顶点坐标无效，请检查单位","Invalid vertex. Check units."));
        }

        internal static CadMesh Encode(IList<Point3D> points, IList<int> faces, long used, CancellationToken token)
        {
            Budget(used + Estimate(points.Count,faces.Count));
            byte[] bytes = new byte[12+points.Count*24+faces.Count*4];
            using (var writer = new BinaryWriter(new MemoryStream(bytes))) {
                writer.Write(0x314d5452); // RTM1
                writer.Write(points.Count);
                writer.Write(faces.Count);
                for (int i=0;i<points.Count;i++) {
                    if ((i&4095)==0) token.ThrowIfCancellationRequested();
                    var p = points[i];
                    writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z);
                }
                for (int i=0;i<faces.Count;i++) writer.Write(faces[i]);
            }
            return Decode(bytes,null,used,token);
        }

        internal static CadMesh Decode(byte[] bytes, string expected, long used, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string key = FieldAsset.Hash(bytes);
            RobotModel.Require(expected == null || expected == key, Ui.Pick("网格摘要不匹配 ","Mesh checksum mismatch ")+expected);
            WeakReference reference;
            lock (cache) {
                if (cache.TryGetValue(key,out reference)) {
                    var found = reference.Target as CadMesh;
                    if (found != null) { Budget(used+found.Cost); return found; }
                }
            }
            var mesh = new CadMesh(bytes,key,used,token);
            lock (cache) {
                if (cache.Count >= RobotModel.MaxNodes*2) cache.Clear();
                cache[key] = new WeakReference(mesh);
            }
            return mesh;
        }

        CadMesh(byte[] bytes, string key, long used, CancellationToken token)
        {
            Bytes = bytes;
            Key = key;
            using (var r = new BinaryReader(new MemoryStream(bytes,false))) {
                int magic = r.ReadInt32(), count = r.ReadInt32(), length = r.ReadInt32();
                string invalid = Ui.Pick("网格格式、长度或索引无效","Invalid mesh format, length or index");
                RobotModel.Require(magic == 0x314d5452 && count>=3 && length>=3 && length%3==0 &&
                    bytes.Length==12+24L*count+4L*length,invalid);
                Cost = Estimate(count,length);
                Budget(used+Cost);
                var points = new Point3D[count];
                for (int i=0;i<count;i++) {
                    if ((i&4095)==0) token.ThrowIfCancellationRequested();
                    points[i]=new Point3D(r.ReadDouble(),r.ReadDouble(),r.ReadDouble());
                    CheckPoint(points[i]);
                }
                int emitted = 0;
                var map = new Dictionary<int,int>();
                for (int at=0;at<length;) {
                    map.Clear();
                    var positions = new Point3DCollection();
                    var indices = new Int32Collection();
                    while (at<length && map.Count+3<=FieldAsset.BatchVertices && indices.Count+3<=FieldAsset.BatchIndices) {
                        if ((at&1023)==0) token.ThrowIfCancellationRequested();
                        for (int k=0;k<3;k++,at++) {
                            int index=r.ReadInt32(), local;
                            RobotModel.Require(index>=0 && index<count,invalid);
                            if (!map.TryGetValue(index,out local)) {
                                local=positions.Count;
                                map.Add(index,local);
                                positions.Add(points[index]);
                            }
                            indices.Add(local);
                        }
                    }
                    emitted+=positions.Count;
                    Cost = Estimate(Math.Max(count,emitted),length);
                    Budget(used+Cost);
                    var batch = new MeshGeometry3D { Positions=positions, TriangleIndices=indices };
                    batch.Freeze();
                    Batches.Add(batch);
                }
            }
        }
    }
}
