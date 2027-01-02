using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace Studio
{
    // All shape data is node-local in millimetres. Only hull Size is a scale.
    internal sealed class Collider
    {
        public string Id, NodeId, Name, Type, Method, Source, Recipe;
        public double[] Position, Rotation, Size, Hull;
        public bool Enabled, Visible, Edited, Approximate;
        public int Slot;

        internal static Collider Create(string nodeId,string type,string name)
        {
            return new Collider {
                Id=Guid.NewGuid().ToString("N"), NodeId=nodeId, Name=name, Type=type, Method="Manual",
                Position=new double[3], Rotation=new double[3], Enabled=true, Visible=true,
                Size=type=="Box" ? new[]{100d,100,100} : type=="ConvexHull" ? new[]{1d,1,1} : new[]{50d,1,100},
                Hull=type=="ConvexHull" ? new[]{-50d,-50,-50, 50,-50,-50, 50,50,-50, -50,50,-50, 0,0,50} : null
            };
        }

        internal Collider Copy()
        {
            var c=(Collider)MemberwiseClone();
            c.Position=Position.ToArray(); c.Rotation=Rotation.ToArray(); c.Size=Size.ToArray();
            if (Hull!=null) c.Hull=Hull.ToArray();
            return c;
        }

        internal void Validate()
        {
            Guid id;
            RobotModel.Require(Guid.TryParseExact(Id,"N",out id) && !String.IsNullOrWhiteSpace(Name) && Name.Length<=256 &&
                (Method=="Manual" || Method=="Auto") && Slot>=0 && Slot<CollisionModel.MaxBodies &&
                (Type=="Box" || Type=="Cylinder" || Type=="Sphere" || Type=="Capsule" || Type=="ConvexHull") &&
                new[]{Position,Rotation,Size}.All(v=>v!=null && v.Length==3 && v.All(x=>Math.Abs(x)<=1e7)) &&
                Size.All(x=>x>0) && (Type=="ConvexHull" ?
                    Hull!=null && Hull.Length>=12 && Hull.Length%3==0 && Hull.Length<=192 && Hull.All(x=>Math.Abs(x)<=1e8) :
                    Hull==null),Ui.Pick("碰撞体的类型、名称或尺寸无效","Invalid collider type, name or dimensions"));
        }

        internal bool SameShape(Collider other)
        {
            if (Type!=other.Type || !Position.SequenceEqual(other.Position) || !Rotation.SequenceEqual(other.Rotation))
                return false;
            if (Type=="Sphere") return Size[0]==other.Size[0];
            if (Type=="Cylinder" || Type=="Capsule") return Size[0]==other.Size[0] && Size[2]==other.Size[2];
            return Size.SequenceEqual(other.Size) && (Hull==null || Hull.SequenceEqual(other.Hull));
        }
    }

    internal sealed class CollisionModel
    {
        internal const int MaxStored=1024, MaxBodies=512, MaxVertices=32768;
        public int Version=1;
        public string Mode="Balanced", Parameters;
        public List<Collider> Bodies=new List<Collider>();

        internal CollisionModel Copy()
        {
            return new CollisionModel { Version=Version,Mode=Mode,Parameters=Parameters,Bodies=Bodies.Select(c=>c.Copy()).ToList() };
        }

        internal void Validate(Dictionary<string,RobotNode> nodes)
        {
            var ids=new HashSet<string>(nodes.Keys);
            RobotModel.Require(Version==1 && (Mode=="Fast" || Mode=="Balanced" || Mode=="Accurate") &&
                Bodies!=null && Bodies.Count<=MaxStored && Bodies.Count(b=>b!=null && b.Enabled)<=MaxBodies,
                Ui.Pick("碰撞配置无效，最多保存 1024 个碰撞体、启用 512 个","Invalid collision settings. Maximum 1024 proxies, 512 active"));
            int count=0;
            foreach (var c in Bodies) {
                RobotModel.Require(c!=null && c.NodeId!=null && nodes.ContainsKey(c.NodeId) && ids.Add(c.Id),
                    Ui.Pick("碰撞体 ID 重复或所属节点不存在","Duplicate collider ID or missing owner"));
                c.Validate();
                count+=CollisionScene.VertexCount(c);
            }
            RobotModel.Require(count<=MaxVertices,Ui.Pick("碰撞顶点超过 32768 个，请简化模型","More than 32768 collision vertices. Simplify the model."));
        }

        static string Vector(double[] v)
        {
            return String.Join(",",v.Select(x=>x.ToString("R",CultureInfo.InvariantCulture)));
        }

        // Rigid edits follow the owner automatically. Resizing, reparenting or
        // replacing its content deserves a review, even for hand-fitted shapes.
        static string Stamp(Dictionary<string,RobotNode> map,string id)
        {
            var node=map[id];
            var value=new StringBuilder(node.Kind+"|"+node.Asset+"|"+Vector(node.Size));
            for (var n=node;n!=null;n=n.Parent==null ? null : map[n.Parent])
                value.Append("|"+n.Id+"|"+Vector(n.Scale));
            // A manual collider on a group can cover several descendants.
            // Hash their relative geometry, independent of tree order or names.
            if (!Geometric(node)) {
                var children=map.Values.ToLookup(n=>n.Parent);
                var pending=new Queue<string>();
                pending.Enqueue(id);
                while (pending.Count>0) {
                    foreach (var child in children[pending.Dequeue()].OrderBy(n=>n.Id,StringComparer.Ordinal)) {
                        value.Append("|"+child.Id+"|"+child.Parent+"|"+child.Kind+"|"+child.Asset+"|"+Vector(child.Size)+
                            "|"+Vector(child.Position)+"|"+Vector(child.Rotation)+"|"+Vector(child.Scale));
                        pending.Enqueue(child.Id);
                    }
                }
            }
            return FieldAsset.Hash(CadImport.Utf8.GetBytes(value.ToString()));
        }

        internal static string Source(RobotModel m,string nodeId)
        {
            return Stamp(m.Nodes.ToDictionary(n=>n.Id),nodeId);
        }

        static bool Geometric(RobotNode n) { return n.Kind!="Group" && n.Kind!="Root"; }

        internal string Status(RobotModel model)
        {
            if (Bodies.Count==0) return Ui.Pick("碰撞模型尚未配置 · 使用默认小车碰撞","No collision model · built-in chassis in use");
            var map=model.Nodes.ToDictionary(n=>n.Id);
            var byNode=Bodies.ToLookup(c=>c.NodeId);
            int missing=model.Nodes.Count(n=>Geometric(n) && !byNode.Contains(n.Id));
            int enabled=Bodies.Count(c=>c.Enabled);
            string text=enabled+"/"+Bodies.Count+Ui.Pick(" 个碰撞体已启用"," colliders enabled");
            if (enabled==0) text+=Ui.Pick(" · 全部禁用，使用默认小车碰撞"," · all disabled, built-in chassis in use");
            if (byNode.Any(group=>{
                string stamp=Stamp(map,group.Key);
                return group.Any(c=>c.Source!=stamp);
            })) text+=Ui.Pick(" · 几何已变更，请检查或重新生成"," · Geometry changed. Review or regenerate.");
            if (missing!=0) text+=Ui.Pick(" · 未配置节点 "," · Unconfigured nodes ")+missing;
            return text;
        }

        // Templates never own a mesh or a draft. A repeated instance gets fresh
        // IDs, and releasing the last CadMesh also releases its cached fits.
        static readonly ConditionalWeakTable<CadMesh,Dictionary<string,List<Collider>>> fits=
            new ConditionalWeakTable<CadMesh,Dictionary<string,List<Collider>>>();

        static List<Collider> Fit(RobotModel model,RobotNode node,string mode,CancellationToken token)
        {
            if (node.Asset==null) return CollisionGenerator.Generate(node,null,mode,token);
            var mesh=model.Assets[node.Asset];
            var cache=fits.GetOrCreateValue(mesh);
            List<Collider> result;
            lock (cache) if (cache.TryGetValue(mode,out result)) return result;
            result=CollisionGenerator.Generate(node,mesh,mode,token);
            token.ThrowIfCancellationRequested();
            lock (cache) cache[mode]=result;
            return result;
        }

        internal static RobotModel Generate(RobotModel model,string scope,string mode,bool overwrite,CancellationToken token,
            bool replaceEdited=false)
        {
            token.ThrowIfCancellationRequested();
            model.Validate();
            var next=model.Copy();
            var map=next.Nodes.ToDictionary(n=>n.Id);
            var selected=map[next.Selected];
            HashSet<string> ids=null;
            switch (scope) {
                case "Group":
                    while (Geometric(selected)) selected=map[selected.Parent];
                    ids=next.Branch(selected.Id); break;
                case "Branch": ids=next.Branch(selected.Id); break;
                case "Selected": ids=new HashSet<string>{selected.Id}; break;
                case "All": case "Missing": break;
                default: throw new ArgumentException("scope");
            }
            var collision=next.Collisions;
            var byNode=collision.Bodies.ToLookup(c=>c.NodeId);
            collision.Mode=mode;
            collision.Parameters=CollisionGenerator.Parameters(mode);
            // A CAD replacement can turn a former mesh slot into an assembly.
            // Remove its previous automatic fit only when refitting that branch.
            if (overwrite && scope!="Missing" && scope!="Selected")
                collision.Bodies.RemoveAll(c=>!Geometric(map[c.NodeId]) && (ids==null || ids.Contains(c.NodeId)) &&
                    c.Method=="Auto" && (!c.Edited || replaceEdited));
            var nodes=next.Nodes.Where(n=>Geometric(n) && (ids==null || ids.Contains(n.Id))).ToList();
            RobotModel.Require(nodes.Count>0,Ui.Pick("所选范围没有可生成的几何体","No geometry in this scope"));
            foreach (var n in nodes) {
                token.ThrowIfCancellationRequested();
                var previous=byNode[n.Id].ToList();
                if (previous.Count>0 && (!overwrite || scope=="Missing")) continue;
                // A hand-fitted member of a compound may no longer correspond
                // to the same partition in another mode. Keep that set intact.
                if (!replaceEdited && previous.Any(c=>c.Method=="Auto" && c.Edited)) continue;
                // Preserve factory hand-fitted proxies, including explicitly disabled details.
                if (n.Part!=null && !replaceEdited && previous.Any(c=>c.Method=="Manual")) continue;
                var candidates=Fit(next,n,mode,token);
                RobotModel.Require(candidates.Count>0,Ui.Pick("无法拟合节点 ","Cannot fit node ")+n.Name);
                collision.Bodies.RemoveAll(c=>c.NodeId==n.Id && c.Method=="Auto");
                string stamp=Stamp(map,n.Id);
                for (int i=0;i<candidates.Count;i++) {
                    var c=candidates[i].Copy();
                    var old=previous.FirstOrDefault(item=>item.Method=="Auto" && item.Slot==i);
                    c.Id=old==null ? Guid.NewGuid().ToString("N") : old.Id;
                    c.Visible=old==null || old.Visible;
                    c.NodeId=n.Id; c.Method="Auto"; c.Slot=i;
                    c.Source=stamp; c.Recipe=mode+" "+collision.Parameters;
                    if (previous.Any(p=>p.Method=="Manual" && p.SameShape(c))) continue;
                    collision.Bodies.Add(c);
                }
                RobotModel.Require(collision.Bodies.Count<=MaxStored && collision.Bodies.Count(c=>c.Enabled)<=MaxBodies,Ui.Pick("最多保存 1024 个碰撞体、启用 512 个，请分组简化","Maximum 1024 stored and 512 active colliders. Simplify the assembly."));
            }
            token.ThrowIfCancellationRequested();
            next.Validate();
            CollisionScene.ValidateGeometry(next,token);
            return next;
        }
    }
}
