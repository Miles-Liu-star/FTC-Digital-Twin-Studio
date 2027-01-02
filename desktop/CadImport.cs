using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed partial class CadImport
    {
        readonly CancellationToken token;
        readonly RobotModel model = RobotModel.New();
        readonly double metres;
        readonly string directory;
        readonly Dictionary<string,string> inputs = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        long used, inputBytes;
        const int SourceLimit = CadMesh.Limit / 2;
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
        static string Invalid { get { return Ui.Pick("CAD 文件损坏或格式不支持","Damaged or unsupported CAD file"); } }
        static void Check(bool condition) { RobotModel.Require(condition,Invalid); }

        CadImport(string file, double unit, CancellationToken cancel)
        {
            RobotModel.Require(unit==.001 || unit==.01 || unit==1,Ui.Pick("请选择毫米、厘米或米","Choose mm, cm or m"));
            directory = Path.GetDirectoryName(Path.GetFullPath(file));
            token = cancel;
            metres = unit;
            model.Root.Name = Path.GetFileNameWithoutExtension(file);
            model.Root.Color = "#B5C5D2";
        }

        internal static byte[] Read(string path, long limit, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            using (var stream = File.OpenRead(path)) {
                RobotModel.Require(stream.Length>0 && stream.Length<=limit,
                    Ui.Pick("文件为空或超出读取预算（剩余 ","File empty or over read budget (remaining ")+
                    (limit/1048576.0).ToString("0.##")+" MiB) · "+Path.GetFileName(path));
                var data = new byte[(int)stream.Length];
                for (int i=0;i<data.Length;) {
                    cancel.ThrowIfCancellationRequested();
                    int count=stream.Read(data,i,Math.Min(65536,data.Length-i));
                    if (count==0) throw new EndOfStreamException(path);
                    i+=count;
                }
                return data;
            }
        }

        byte[] Input(string path)
        {
            var bytes=Read(path,SourceLimit-inputBytes,token);
            inputBytes+=bytes.Length;
            inputs[path]=FieldAsset.Hash(bytes);
            return bytes;
        }

        string Relative(string name)
        {
            name = Uri.UnescapeDataString(name).Replace('/','\\');
            Check(!Path.IsPathRooted(name) && !name.Contains(":") && !name.Split('\\').Contains(".."));
            string path=directory;
            foreach (string part in name.Split('\\')) {
                if (part=="" || part==".") continue;
                Check(part.Trim()==part && !part.EndsWith("."));
                path=Path.Combine(path,part);
                Check((File.GetAttributes(path) & FileAttributes.ReparsePoint)==0);
            }
            return path;
        }

        // One recent import per editor, verified by content including local sidecars.
        internal sealed class Session
        {
            string source;
            double unit;
            Dictionary<string,string> inputs;
            RobotModel previous;

            internal RobotModel Parse(string file, double scale, CancellationToken token,Action<string> progress=null)
            {
                var reader=new CadImport(file,scale,token);
                var bytes=reader.Input(file);
                if (progress!=null) progress(Ui.Pick("校验依赖并解析 ","Checking dependencies and decoding ")+Path.GetFileName(file));
                token.ThrowIfCancellationRequested();
                if (file==source && unit==scale && inputs[file]==reader.inputs[file]) {
                    bool same=true;
                    foreach (var pair in inputs) {
                        if (pair.Key==file) continue;
                        reader.Input(pair.Key);
                        if (reader.inputs[pair.Key]!=pair.Value) { same=false; break; }
                    }
                    if (same) return previous.Copy();
                    reader.inputBytes=bytes.Length;
                    reader.inputs.Clear();
                    reader.inputs.Add(file,inputs[file]);
                }
                try {
                    reader.ParseFile(file,bytes);
                } catch (Exception ex) {
                    if (ex is OperationCanceledException || ex is IOException || ex is InvalidDataException ||
                        ex is UnauthorizedAccessException) throw;
                    throw new InvalidDataException(Invalid+" · "+Path.GetFileName(file),ex);
                }
                token.ThrowIfCancellationRequested();
                if (progress!=null) progress(Ui.Pick("正在验证模型层级和资源…","Validating hierarchy and resources…"));
                Check(reader.model.Assets.Count>0);
                reader.model.Validate();
                source=file; unit=scale; inputs=reader.inputs; previous=reader.model;
                return previous.Copy();
            }
        }

        void ParseFile(string file,byte[] bytes)
        {
            switch (Path.GetExtension(file).ToLowerInvariant()) {
                case ".glb": Gltf(bytes,true); break;
                case ".gltf": Gltf(bytes,false); break;
                case ".stl": Stl(bytes); break;
                case ".obj": Obj(bytes); break;
                default: throw new InvalidDataException(Ui.Pick("仅支持 GLB、glTF、STL、OBJ","Expected GLB, glTF, STL or OBJ"));
            }
        }

        // Work on a separate draft and commit only after the entire assembly validates.
        // Imported IDs are regenerated per instance, then remain stable on disk.
        internal static RobotModel Attach(RobotModel draft, RobotModel part, bool replace, int axis, bool ground)
        {
            var next=draft.Copy();
            var target=next.Find(next.Selected);
            var root=part.Root;
            root.Rotation=axis==1 ? new[]{90d,0,0} : axis==2 ? new[]{0d,-90,0} : new double[3];
            if (ground) {
                var box=RobotScene.Build(part,null).Bounds;
                Check(!box.IsEmpty);
                root.Position=new[]{-1000*(box.X+box.SizeX/2),-1000*(box.Y+box.SizeY/2),-1000*box.Z};
            }
            var ids=part.Nodes.ToDictionary(n=>n.Id,n=>Guid.NewGuid().ToString("N"));
            var parent=target.Id;
            // A flat part can occupy the existing slot directly. An axis/origin
            // correction or source assembly needs its own local transform below it.
            var flat=part.Nodes.Count==2 && part.Nodes[1].Local().IsIdentity &&
                part.Nodes[1].Kind=="Mesh" && (!replace || root.Local().IsIdentity);
            if (replace) {
                Check(target.Kind!="Root");
                // A group represents an assembly. Replacing that assembly is explicit.
                if (target.Kind=="Group") {
                    var old=next.Branch(target.Id);
                    next.Nodes.RemoveAll(n=>n.Id!=target.Id && old.Contains(n.Id));
                }
                if (target.Part!=null) {
                    target.Part.Source=root.Name;
                    target.Part.Confidence="unverified";
                    target.Part.Accuracy="Estimated Model";
                }
                target.Kind="Group";
                target.Asset=null;
            }
            target.Expanded=true;
            if (flat) {
                var leaf=part.Nodes[1];
                if (replace) {
                    target.Kind="Mesh";
                    target.Asset=leaf.Asset;
                    target.Color=leaf.Color;
                } else {
                    var child=leaf.Copy();
                    child.Id=ids[root.Id];
                    child.Parent=parent;
                    child.Position=root.Position.ToArray();
                    child.Rotation=root.Rotation.ToArray();
                    next.Nodes.Add(child);
                }
            } else foreach (var n in part.Nodes) {
                var child=n.Copy();
                child.Id=ids[n.Id];
                child.Parent=n==root ? parent : ids[n.Parent];
                if (n==root) child.Kind="Group";
                next.Nodes.Add(child);
            }
            foreach (var mesh in part.Assets) next.Assets[mesh.Key]=mesh.Value;
            next.Selected=replace ? parent : ids[root.Id];
            next.Trim();
            next.Validate();
            return next;
        }

        RobotNode Add(string kind,string name,string parent)
        {
            RobotModel.Require(model.Nodes.Count<RobotModel.MaxNodes,Ui.Pick("装配超过节点预算","Assembly exceeds node budget"));
            var node=RobotNode.Create(kind,name,parent);
            model.Nodes.Add(node);
            return node;
        }

        void Bind(RobotNode node,CadMesh mesh,string color)
        {
            used+=mesh.Cost;
            CadMesh.Budget(used);
            model.Assets[mesh.Key]=mesh;
            node.Kind="Mesh";
            node.Asset=mesh.Key;
            node.Color=color;
        }

        static double Number(string text)
        {
            double d;
            Check(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out d) && Math.Abs(d)<=1e12);
            return d;
        }

        Point3D Vertex(string[] words)
        {
            Check(words.Length>=4);
            var p=new Point3D(Number(words[1])*metres,Number(words[2])*metres,Number(words[3])*metres);
            CadMesh.CheckPoint(p);
            return p;
        }

        IEnumerable<string[]> Lines(byte[] bytes)
        {
            using (var reader=new StreamReader(new MemoryStream(bytes,false),Utf8,true)) {
                string line;
                while ((line=reader.ReadLine())!=null) {
                    token.ThrowIfCancellationRequested();
                    Check(line.Length<=65536 && line.IndexOf('\0')<0);
                    int at=line.IndexOf('#');
                    if (at>=0) line=line.Substring(0,at);
                    var words=line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length>0) yield return words;
                }
            }
        }

        void Stl(byte[] bytes)
        {
            var vertices=new List<Point3D>();
            var indices=new List<int>();
            long faces=bytes.Length>=84 ? BitConverter.ToUInt32(bytes,80) : 0;
            if (faces>0 && 84L+50L*faces==bytes.Length) {
                CadMesh.Budget(CadMesh.Estimate(3*faces,3*faces));
                using (var r=new BinaryReader(new MemoryStream(bytes,false))) {
                    r.BaseStream.Position=84;
                    for (int i=0;i<faces;i++) {
                        token.ThrowIfCancellationRequested();
                        r.BaseStream.Position+=12;
                        for (int j=0;j<3;j++) vertices.Add(new Point3D(r.ReadSingle()*metres,r.ReadSingle()*metres,r.ReadSingle()*metres));
                        r.ReadUInt16();
                    }
                }
            } else {
                int state=0;
                foreach (var w in Lines(bytes)) {
                    switch (w[0].ToLowerInvariant()) {
                        case "solid": Check(state==0); state=1; break;
                        case "facet": Check(state==1); state=2; break;
                        case "outer": Check(state==2 && w.Length==2 && w[1].ToLowerInvariant()=="loop"); state=3; break;
                        case "vertex":
                            Check(state>=3 && state<=5);
                            CadMesh.Budget(CadMesh.Estimate(vertices.Count+1,vertices.Count+1));
                            vertices.Add(Vertex(w)); state++; break;
                        case "endloop": Check(state==6); state=7; break;
                        case "endfacet": Check(state==7); state=1; break;
                        case "endsolid": Check(state==1); state=0; break;
                        default: throw new InvalidDataException(Invalid);
                    }
                }
                Check(state==0);
            }
            for (int i=0;i<vertices.Count;i++) indices.Add(i);
            Bind(Add("Mesh",model.Root.Name,model.Root.Id),CadMesh.Encode(vertices,indices,used,token),"#B5C5D2");
        }

        static string Rgb(double r,double g,double b)
        {
            Check(r>=0 && r<=1 && g>=0 && g<=1 && b>=0 && b<=1);
            return String.Format("#{0:X2}{1:X2}{2:X2}",(int)Math.Round(255*r),(int)Math.Round(255*g),(int)Math.Round(255*b));
        }

        void Obj(byte[] bytes)
        {
            var colors=new Dictionary<string,string>();
            var points=new List<Point3D>();
            var local=new Dictionary<int,int>();
            var vertices=new List<Point3D>();
            var indices=new List<int>();
            string name=model.Root.Name, material="";
            Action flush=delegate {
                if (indices.Count==0) return;
                string color;
                if (!colors.TryGetValue(material,out color)) color="#B5C5D2";
                Bind(Add("Mesh",name,model.Root.Id),CadMesh.Encode(vertices,indices,used,token),color);
                local.Clear(); vertices.Clear(); indices.Clear();
            };
            foreach (var w in Lines(bytes)) {
                switch (w[0]) {
                    case "mtllib":
                        string current=null;
                        foreach (var line in Lines(Input(Relative(String.Join(" ",w.Skip(1)))))) {
                            if (line[0]=="newmtl") current=String.Join(" ",line.Skip(1));
                            if (line[0]=="Kd" && current!=null && line.Length>=4) {
                                Check(colors.Count<16384);
                                colors[current]=Rgb(Number(line[1]),Number(line[2]),Number(line[3]));
                            }
                        }
                        break;
                    case "o": case "g":
                        flush(); name=w.Length>1 ? String.Join(" ",w.Skip(1)) : model.Root.Name; break;
                    case "usemtl":
                        flush(); material=String.Join(" ",w.Skip(1)); break;
                    case "v":
                        CadMesh.Budget(CadMesh.Estimate(points.Count+1,0));
                        points.Add(Vertex(w)); break;
                    case "f":
                        Check(w.Length>=4);
                        int first=0, last=0;
                        for (int i=1;i<w.Length;i++) {
                            int index=int.Parse(w[i].Split('/')[0],CultureInfo.InvariantCulture);
                            index=index<0 ? points.Count+index : index-1;
                            Check(index>=0 && index<points.Count);
                            int id;
                            if (!local.TryGetValue(index,out id)) {
                                id=vertices.Count;
                                vertices.Add(points[index]);
                                local.Add(index,id);
                            }
                            if (i==1) first=id;
                            if (i>=3) { indices.Add(first); indices.Add(last); indices.Add(id); }
                            last=id;
                        }
                        CadMesh.Budget(used+CadMesh.Estimate(vertices.Count,indices.Count));
                        break;
                }
            }
            flush();
        }
    }
}
