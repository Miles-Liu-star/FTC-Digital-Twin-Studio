using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Studio
{
    internal sealed partial class CadImport
    {
        Json doc;
        readonly List<ArraySegment<byte>> buffers=new List<ArraySegment<byte>>();
        readonly HashSet<int> visited=new HashSet<int>();
        readonly Dictionary<int,CadMesh[]> meshes=new Dictionary<int,CadMesh[]>();

        static IList ArrayOf(Json obj,string key)
        {
            if (!obj.ContainsKey(key)) return new object[0];
            Check(obj[key] is IList);
            return (IList)obj[key];
        }

        Json Item(string key,int at)
        {
            var list=ArrayOf(doc,key);
            Check(at>=0 && at<list.Count && list[at] is Json);
            return (Json)list[at];
        }

        static int Index(object value)
        {
            Check(value is int && (int)value>=0);
            return (int)value;
        }

        static int Int(Json obj,string key,int fallback=-1)
        {
            return obj.ContainsKey(key) ? Index(obj[key]) : fallback;
        }

        static double[] Values(Json obj,string key,params double[] fallback)
        {
            if (!obj.ContainsKey(key)) return fallback;
            var list=ArrayOf(obj,key);
            Check(list.Count==fallback.Length);
            for (int i=0;i<list.Count;i++) {
                Check(list[i] is double || list[i] is int || list[i] is decimal || list[i] is long);
                fallback[i]=Convert.ToDouble(list[i],CultureInfo.InvariantCulture);
                Check(Math.Abs(fallback[i])<=1e12);
            }
            return fallback;
        }

        static string Label(Json obj,string fallback)
        {
            string name=obj.ContainsKey("name") ? obj["name"] as string : null;
            return String.IsNullOrWhiteSpace(name) ? fallback : name;
        }

        void Gltf(byte[] data,bool binary)
        {
            int start=0, length=data.Length;
            var bin=new ArraySegment<byte>();
            if (binary) {
                using (var r=new BinaryReader(new MemoryStream(data,false))) {
                    Check(r.ReadUInt32()==0x46546c67 && r.ReadUInt32()==2 && r.ReadUInt32()==data.Length);
                    length=r.ReadInt32();
                    start=20;
                    Check(length>0 && length%4==0 && length<=data.Length-start && r.ReadUInt32()==0x4e4f534a);
                    r.BaseStream.Position=start+length;
                    while (r.BaseStream.Position<data.Length) {
                        int size=r.ReadInt32();
                        uint type=r.ReadUInt32();
                        Check(size>0 && size%4==0 && size<=data.Length-r.BaseStream.Position);
                        if (type==0x004e4942) {
                            Check(bin.Array==null);
                            bin=new ArraySegment<byte>(data,(int)r.BaseStream.Position,size);
                        }
                        r.BaseStream.Position+=size;
                    }
                }
            }
            // Bound metadata separately from embedded base64 payloads. Reject
            // pathological arrays before allocating a serializer object per item.
            int separators=0;
            for (int i=start;i<start+length;i++) {
                if (data[i]==',' || data[i]=='{' || data[i]=='[' || data[i]==':') separators++;
                if ((i&65535)==0) token.ThrowIfCancellationRequested();
            }
            CadMesh.Budget(64L*separators+2L*length);
            var serializer=new JavaScriptSerializer { MaxJsonLength=SourceLimit, RecursionLimit=48 };
            doc=serializer.DeserializeObject(Utf8.GetString(data,start,length).TrimStart('\uFEFF')) as Json;
            Check(doc!=null && doc.ContainsKey("asset") && doc["asset"] is Json);
            var asset=(Json)doc["asset"];
            RobotModel.Require(asset.ContainsKey("version") && (string)asset["version"]=="2.0" &&
                ArrayOf(doc,"extensionsRequired").Count==0,Ui.Pick("仅支持无需扩展的 glTF 2.0","Requires glTF 2.0 without mandatory extensions"));
            foreach (Json b in ArrayOf(doc,"buffers")) {
                token.ThrowIfCancellationRequested();
                int size=Int(b,"byteLength");
                Check(size>0);
                if (!b.ContainsKey("uri")) {
                    Check(buffers.Count==0 && bin.Count>=size && bin.Count-size<=3);
                    buffers.Add(new ArraySegment<byte>(data,bin.Offset,size));
                } else {
                    var uri=(string)b["uri"];
                    byte[] bytes;
                    if (uri.StartsWith("data:",StringComparison.OrdinalIgnoreCase)) {
                        int comma=uri.IndexOf(',');
                        Check(comma>0 && uri.Substring(0,comma).EndsWith(";base64",StringComparison.OrdinalIgnoreCase));
                        bytes=Convert.FromBase64String(uri.Substring(comma+1));
                    } else bytes=Input(Relative(uri));
                    Check(bytes.Length>=size);
                    buffers.Add(new ArraySegment<byte>(bytes,0,size));
                }
            }
            var roots=new List<int>();
            var nodes=ArrayOf(doc,"nodes");
            if (ArrayOf(doc,"scenes").Count>0) {
                foreach (var root in ArrayOf(Item("scenes",Int(doc,"scene",0)),"nodes")) roots.Add(Index(root));
            } else {
                var children=new HashSet<int>();
                foreach (Json n in nodes) foreach (var child in ArrayOf(n,"children")) children.Add(Index(child));
                roots.AddRange(Enumerable.Range(0,nodes.Count).Where(i=>!children.Contains(i)));
            }
            foreach (int i in roots) Visit(i,model.Root.Id,1);
            if (ArrayOf(doc,"scenes").Count==0) Check(visited.Count==nodes.Count);
        }

        void Visit(int index,string parent,int depth)
        {
            token.ThrowIfCancellationRequested();
            RobotModel.Require(depth<RobotModel.MaxDepth && visited.Add(index),Ui.Pick("glTF 层级过深、重复或循环引用","Deep, shared or cyclic glTF node"));
            Json source=Item("nodes",index);
            var node=Add("Group",Label(source,Ui.Pick("节点 ","Node ")+index),parent);
            Transform(source,node);
            if (source.ContainsKey("mesh")) {
                int id=Int(source,"mesh");
                Json mesh=Item("meshes",id);
                var primitives=ArrayOf(mesh,"primitives");
                Check(primitives.Count>0 && primitives.Count<=RobotModel.MaxNodes);
                CadMesh[] geometry;
                if (!meshes.TryGetValue(id,out geometry)) meshes[id]=geometry=new CadMesh[primitives.Count];
                for (int j=0;j<primitives.Count;j++) {
                    var p=(Json)primitives[j];
                    if (geometry[j]==null) geometry[j]=Primitive(p);
                    var leaf=primitives.Count==1 ? node : Add("Mesh",Label(mesh,node.Name)+" · "+(j+1),node.Id);
                    if (primitives.Count==1 && !source.ContainsKey("name")) leaf.Name=Label(mesh,node.Name);
                    Bind(leaf,geometry[j],BaseColor(p));
                }
            }
            foreach (var child in ArrayOf(source,"children")) Visit(Index(child),node.Id,depth+1);
        }

        string BaseColor(Json p)
        {
            if (!p.ContainsKey("material")) return "#FFFFFF";
            var material=Item("materials",Int(p,"material"));
            if (!material.ContainsKey("pbrMetallicRoughness")) return "#FFFFFF";
            var c=Values((Json)material["pbrMetallicRoughness"],"baseColorFactor",1,1,1,1);
            Check(c.All(x=>x>=0 && x<=1));
            var color=Color.FromScRgb((float)c[3],(float)c[0],(float)c[1],(float)c[2]);
            return String.Format("#{0:X2}{1:X2}{2:X2}{3:X2}",color.A,color.R,color.G,color.B);
        }

        void Transform(Json source,RobotNode n)
        {
            var rotation=Matrix3D.Identity;
            if (source.ContainsKey("matrix")) {
                Check(!source.ContainsKey("translation") && !source.ContainsKey("scale") && !source.ContainsKey("rotation"));
                var m=Values(source,"matrix",new double[16]);
                Check(m[3]==0 && m[7]==0 && m[11]==0 && m[15]==1);
                var a=new Vector3D(m[0],m[1],m[2]);
                var b=new Vector3D(m[4],m[5],m[6]);
                var c=new Vector3D(m[8],m[9],m[10]);
                n.Scale=new[]{a.Length,b.Length,c.Length};
                if (Vector3D.DotProduct(Vector3D.CrossProduct(a,b),c)<0) n.Scale[0]*=-1;
                a/=n.Scale[0]; b/=n.Scale[1]; c/=n.Scale[2];
                Check(Math.Abs(Vector3D.DotProduct(a,b))+Math.Abs(Vector3D.DotProduct(a,c))+Math.Abs(Vector3D.DotProduct(b,c))<1e-5);
                rotation=new Matrix3D(a.X,a.Y,a.Z,0,b.X,b.Y,b.Z,0,c.X,c.Y,c.Z,0,0,0,0,1);
                n.Position=new[]{m[12],m[13],m[14]};
            } else {
                n.Position=Values(source,"translation",0,0,0);
                n.Scale=Values(source,"scale",1,1,1);
                var q=Values(source,"rotation",0,0,0,1);
                Check(Math.Abs(q.Sum(value=>value*value)-1)<.001);
                var quaternion=new Quaternion(q[0],q[1],q[2],q[3]);
                quaternion.Normalize();
                rotation.Rotate(quaternion);
            }
            n.Position=n.Position.Select(value=>value*metres*1000).ToArray();
            double y=Math.Asin(Math.Max(-1,Math.Min(1,-rotation.M13)));
            bool pole=Math.Abs(Math.Cos(y))<1e-7;
            double x=pole ? Math.Atan2(-rotation.M32,rotation.M22) : Math.Atan2(rotation.M23,rotation.M33);
            double z=pole ? 0 : Math.Atan2(rotation.M12,rotation.M11);
            n.Rotation=new[]{x*180/Math.PI,y*180/Math.PI,z*180/Math.PI};
        }

        sealed class Access
        {
            internal byte[] Data;
            internal int Offset, Step, Width, Count;
        }

        Access View(int index,bool position)
        {
            var a=Item("accessors",index);
            var view=Item("bufferViews",Int(a,"bufferView"));
            int format=Int(a,"componentType"), count=Int(a,"count");
            int width=position ? 12 : format==5121 ? 1 : format==5123 ? 2 : 4;
            Check(!a.ContainsKey("sparse") && count>0 && (position ?
                (string)a["type"]=="VEC3" && format==5126 :
                (string)a["type"]=="SCALAR" && (format==5121 || format==5123 || format==5125)));
            int step=Int(view,"byteStride",width), b=Int(view,"buffer");
            int start=Int(view,"byteOffset",0), offset=Int(a,"byteOffset",0), size=Int(view,"byteLength");
            Check(b>=0 && b<buffers.Count && step>=width && step<=252 && (long)start+size<=buffers[b].Count &&
                offset+(count-1L)*step+width<=size);
            return new Access { Data=buffers[b].Array, Offset=buffers[b].Offset+start+offset, Step=step, Count=count, Width=width };
        }

        CadMesh Primitive(Json p)
        {
            RobotModel.Require(Int(p,"mode",4)==4,Ui.Pick("只支持三角形网格","Only triangle primitives are supported"));
            var points=View(Int((Json)p["attributes"],"POSITION"),true);
            var indices=p.ContainsKey("indices") ? View(Int(p,"indices"),false) : null;
            int length=indices==null ? points.Count : indices.Count;
            Check(length%3==0);
            CadMesh.Budget(used+CadMesh.Estimate(points.Count,length));
            var vertices=new Point3D[points.Count];
            var faces=new int[length];
            for (int i=0;i<points.Count;i++) {
                if ((i&4095)==0) token.ThrowIfCancellationRequested();
                int at=points.Offset+i*points.Step;
                vertices[i]=new Point3D(BitConverter.ToSingle(points.Data,at)*metres,
                    BitConverter.ToSingle(points.Data,at+4)*metres,BitConverter.ToSingle(points.Data,at+8)*metres);
            }
            for (int i=0;i<length;i++) {
                if ((i&4095)==0) token.ThrowIfCancellationRequested();
                if (indices==null) { faces[i]=i; continue; }
                int at=indices.Offset+i*indices.Step;
                faces[i]=indices.Width==1 ? indices.Data[at] : indices.Width==2 ?
                    BitConverter.ToUInt16(indices.Data,at) : BitConverter.ToInt32(indices.Data,at);
            }
            return CadMesh.Encode(vertices,faces,used,token);
        }
    }
}
