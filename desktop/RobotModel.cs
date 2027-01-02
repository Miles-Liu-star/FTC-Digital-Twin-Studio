using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media.Media3D;

namespace Studio
{
    // Flat manifest. Parent is the sole authority for child membership. Never
    // derive a binding key from a display name, tree position or mesh digest.
    internal sealed class RobotNode
    {
        public ComponentSpec Part;
        public ChassisPhysics Physics;
        public MecanumSpec Wheel;
        public string Id, Parent, Name, Kind, Asset;
        public double[] Position, Rotation, Scale, Size;
        public bool Visible, Expanded;
        public string Color;

        internal static RobotNode Create(string kind, string name, string parent)
        {
            return new RobotNode {
                Id = Guid.NewGuid().ToString("N"), Parent = parent, Kind = kind, Name = name,
                Position = new double[3], Rotation = new double[3], Scale = new[]{1d,1,1},
                Size = new[]{100d,100,100}, Visible = true, Expanded = true, Color = "#31AEBC"
            };
        }

        internal RobotNode Copy()
        {
            var n = (RobotNode)MemberwiseClone();
            n.Part = Part==null ? null : Part.Copy();
            n.Physics = Physics==null ? null : Physics.Copy();
            n.Wheel = Wheel==null ? null : Wheel.Copy();
            n.Position = Position.ToArray();
            n.Rotation = Rotation.ToArray();
            n.Scale = Scale.ToArray();
            n.Size = Size.ToArray();
            return n;
        }

        // Local XYZ Euler degrees, in that order. WPF uses row vectors.
        internal Matrix3D Local()
        {
            var m = Matrix3D.Identity;
            m.Scale(new Vector3D(Scale[0], Scale[1], Scale[2]));
            m.Rotate(new Quaternion(new Vector3D(1,0,0), Rotation[0]));
            m.Rotate(new Quaternion(new Vector3D(0,1,0), Rotation[1]));
            m.Rotate(new Quaternion(new Vector3D(0,0,1), Rotation[2]));
            m.Translate(new Vector3D(Position[0],Position[1],Position[2])/1000);
            return m;
        }

        internal void Validate()
        {
            if (Part!=null) RobotModel.Require(Part.Mass>0 && Part.Mass<100 && Part.Inertia!=null &&
                Part.Inertia.Length==3 && Part.Inertia.All(x=>x>0 && x<100),"Invalid component mass/inertia");
            if (Physics!=null) Physics.Validate();
            if (Kind=="Mecanum") {
                RobotModel.Require(Wheel!=null,"Missing mecanum specification");
                Wheel.Validate();
            }
            Guid guid;
            RobotModel.Require(Guid.TryParseExact(Id,"N",out guid) && !String.IsNullOrWhiteSpace(Name) &&
                Name.Length <= 256 && new[]{"Root","Group","Mesh","Box","Cylinder","Sphere","Mecanum"}.Contains(Kind) &&
                (Kind == "Mesh" ? Regex.IsMatch(Asset ?? "", @"\A[a-f0-9]{64}\z") : Asset == null) &&
                Regex.IsMatch(Color ?? "", @"\A#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\z"),
                Ui.Pick("节点、资源标识或颜色无效", "Invalid node, resource key or color"));
            foreach (var v in new[]{Position,Rotation,Scale,Size})
                RobotModel.Require(v != null && v.Length == 3 && v.All(x => Math.Abs(x) <= 1e7) &&
                    ScaleSafe(v), Ui.Pick("变换或尺寸无效，尺寸须为正，缩放不能为零", "Invalid transform or size. Use positive dimensions and nonzero scale."));
        }

        bool ScaleSafe(double[] v)
        {
            if (v == Scale) return v.All(x => Math.Abs(x) >= 1e-7);
            return v != Size || v.All(x => x > 0);
        }
    }

    internal sealed class RobotModel
    {
        public int Version;
        public string Units, Selected;
        public string ModelId, DisplayName;
        public bool Imported, FeedTest;
        public List<RobotNode> Nodes;
        public DrivetrainConfig Drivetrain;
        public List<ActuatorBinding> Bindings=new List<ActuatorBinding>();
        // Missing on Stage 1 manifests. An empty list selects the built-in chassis.
        public CollisionModel Collisions = new CollisionModel();
        internal string Revision;
        internal readonly Dictionary<string,CadMesh> Assets = new Dictionary<string,CadMesh>();
        internal const int MaxNodes = 1024, MaxDepth = 32;
        internal RobotNode Root { get { return Nodes.Single(n => n.Kind == "Root"); } }
        internal RobotNode Find(string id) { return Nodes.First(n => n.Id == id); }

        internal static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        internal static RobotModel New()
        {
            var root = RobotNode.Create("Root",Ui.Pick("机器人","Robot"),null);
            return new RobotModel { Version=1, Units="mm", Selected=root.Id, Nodes=new List<RobotNode>{root} };
        }

        internal RobotModel Copy()
        {
            var copy = new RobotModel { Version=Version, Units=Units, Selected=Selected, Revision=Revision,
                ModelId=ModelId, DisplayName=DisplayName, Imported=Imported, FeedTest=FeedTest, Nodes=Nodes.Select(n=>n.Copy()).ToList(),
                Drivetrain=Drivetrain==null ? null : Drivetrain.Copy(),
                Bindings=Bindings.Select(b=>b.Copy()).ToList(), Collisions=Collisions.Copy() };
            foreach (var pair in Assets) copy.Assets.Add(pair.Key,pair.Value);
            return copy;
        }

        internal HashSet<string> Branch(string id)
        {
            var set = new HashSet<string>{id};
            var children = Nodes.ToLookup(n=>n.Parent);
            var queue = new Queue<string>();
            queue.Enqueue(id);
            while (queue.Count != 0)
                foreach (var child in children[queue.Dequeue()])
                    if (set.Add(child.Id)) queue.Enqueue(child.Id);
            return set;
        }

        internal Matrix3D World(string id)
        {
            var result=Matrix3D.Identity;
            while (id!=null) {
                var node=Find(id);
                result.Append(node.Local());
                id=node.Parent;
            }
            return result;
        }

        internal void Remove(string id)
        {
            var parent = Find(id).Parent;
            Require(parent != null, Ui.Pick("不能删除根节点","Cannot delete root"));
            var ids = Branch(id);
            Nodes.RemoveAll(n => ids.Contains(n.Id));
            Selected = parent;
            Trim();
        }

        internal void Trim()
        {
            var ids = new HashSet<string>(Nodes.Select(n=>n.Id));
            Collisions.Bodies.RemoveAll(c=>!ids.Contains(c.NodeId));
            Bindings.RemoveAll(b=>!ids.Contains(b.NodeId));
            if (Drivetrain!=null) {
                if (!ids.Contains(Drivetrain.ChassisId)) Drivetrain.ChassisId=null;
                foreach (var w in Drivetrain.Wheels) {
                    if (w.NodeId==null || Nodes.Any(n=>n.Id==w.NodeId && n.Parent==Drivetrain.ChassisId)) continue;
                    w.NodeId=w.BindingId=null;
                    Drivetrain.Enabled=false;
                }
                Wiring.SyncWheels(this);
            }
            var used = new HashSet<string>(Nodes.Select(n=>n.Asset));
            foreach (string key in Assets.Keys.Where(k=>!used.Contains(k)).ToList()) Assets.Remove(key);
        }

        // Validate topology before any recursive WPF or tree construction.
        internal void Validate(bool loaded = true)
        {
            Require(Version == 1 && Units == "mm",Ui.Pick("模型版本或单位不兼容","Unsupported model version or units"));
            Require(Nodes != null && Nodes.Count > 0 && Nodes.Count <= MaxNodes && Nodes.All(n=>n!=null),
                Ui.Pick("节点列表无效或超过 1024 个节点","Invalid list or more than 1024 nodes"));
            var map = new Dictionary<string,RobotNode>();
            foreach (var node in Nodes) {
                node.Validate();
                Require(!map.ContainsKey(node.Id),Ui.Pick("节点标识重复","Duplicate node ID"));
                map.Add(node.Id,node);
            }
            Require(Nodes.Count(n=>n.Kind=="Root")==1 && Selected!=null && map.ContainsKey(Selected),
                Ui.Pick("根节点或选中节点无效","Invalid root or selection"));
            long cost = 0;
            foreach (var n in Nodes) {
                var cursor = n;
                var world = Matrix3D.Identity;
                for (int depth=0; ; depth++) {
                    Require(depth < MaxDepth && (cursor.Parent == null) == (cursor.Kind == "Root"),
                        Ui.Pick("循环引用、层级超过 32 层或根节点错误","Cycle, depth above 32 or invalid root"));
                    world.Append(cursor.Local());
                    if (cursor.Parent == null) break;
                    Require(map.TryGetValue(cursor.Parent,out cursor),Ui.Pick("父节点不存在","Missing parent"));
                }
                // Keep accumulated transforms in a usable range for single-precision rendering.
                Require(world.HasInverse && Math.Abs(world.OffsetX)+Math.Abs(world.OffsetY)+Math.Abs(world.OffsetZ) < 1e7 &&
                    world.Transform(new Vector3D(1,0,0)).Length < 1e7 && world.Transform(new Vector3D(0,1,0)).Length < 1e7 &&
                    world.Transform(new Vector3D(0,0,1)).Length < 1e7,Ui.Pick("累计变换超出范围","Combined transform out of range"));
                if (loaded && n.Asset != null) {
                    CadMesh mesh;
                    Require(Assets.TryGetValue(n.Asset,out mesh),Ui.Pick("缺少网格 ","Missing mesh ")+n.Asset);
                    cost += mesh.Cost;
                }
            }
            CadMesh.Budget(cost);
            Require(Collisions!=null,Ui.Pick("碰撞清单损坏","Damaged collision manifest"));
            Collisions.Validate(map);
            var ids=new HashSet<string>(map.Keys.Concat(Collisions.Bodies.Select(c=>c.Id)));
            Require(Bindings!=null && Bindings.Count<Nodes.Count,Ui.Pick("绑定清单无效","Invalid binding list"));
            var unbound=new HashSet<string>(Nodes.Where(n=>n.Parent!=null).Select(n=>n.Id));
            var devices=new HashSet<string>();
            var names=new HashSet<string>();
            foreach (var binding in Bindings) {
                Require(binding!=null && ids.Add(binding.Id) && unbound.Remove(binding.NodeId) &&
                    (!binding.Enabled || devices.Add(binding.DeviceId) && names.Add(binding.HardwareName)),
                    Ui.Pick("每个零件和驱动设备只能连接一次","Choose a distinct part and actuator"));
                binding.Validate();
            }
            if (Drivetrain!=null) Drivetrain.Validate();
        }
    }
}
