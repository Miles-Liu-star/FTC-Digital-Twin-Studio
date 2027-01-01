using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace Studio
{
    internal sealed class ModelEntry
    {
        internal const string DefaultId="builtin:default";
        internal string Id, Key, Name, Revision, Error;
        internal bool Imported;
        internal bool BuiltIn { get { return Id==DefaultId; } }
        internal bool Editable { get { return Id!=null && Error==null; } }
        internal bool Customized { get { return BuiltIn && Revision!=null; } }
        internal string Label { get { return BuiltIn ? Ui.Pick("默认机器人","Default Robot") : Name; } }
        public override string ToString() { return Label; }
    }

    internal sealed class RobotModelStore
    {
        internal ModelEntry Default { get { return new ModelEntry { Id=ModelEntry.DefaultId,Name=Ui.Pick("默认机器人","Default Robot") }; } }
        // Outside the flat user library. Neither a user filename nor an imported
        // manifest can take ownership of the reserved default ID.
        string OverridePath { get { return Path.Combine(folder,"builtin","default.json"); } }

        internal ModelEntry DefaultEntry()
        {
            var entry=Default;
            if (File.Exists(OverridePath))
                entry.Revision=FieldAsset.Hash(CadImport.Read(OverridePath,ManifestLimit,CancellationToken.None));
            return entry;
        }

        void CheckDefault(ModelEntry entry)
        {
            RobotModel.Require(entry.BuiltIn && DefaultEntry().Revision==entry.Revision,
                Ui.Pick("默认机器人已更改，请重新加载。","Default robot changed. Reload it first."));
        }

        internal void RestoreTemplate(ModelEntry entry)
        {
            using (Lock()) {
                CheckDefault(entry);
                if (entry.Customized) File.Delete(OverridePath);
            }
        }
        readonly string folder;
        const int ManifestLimit=4*1024*1024;

        internal RobotModelStore(ProfileStore profiles)
        {
            folder=Path.Combine(profiles.LibraryDirectory,"models");
        }

        string Manifest(string name)
        {
            ProfileStore.ValidateName(name);
            return Path.Combine(folder,name+".json");
        }

        string Asset(string key) { return Path.Combine(folder,"meshes",key+".rtm"); }

        string Selection { get { return Path.Combine(folder,"current.txt"); } }

        // Old manifests keep their original storage keys, even on rename. New files
        // use GUIDs. The legacy profile field is consulted only before first selection.
        internal ModelEntry Resolve(string profile)
        {
            if (File.Exists(Selection)) {
                string id=File.ReadAllText(Selection);
                if (id==ModelEntry.DefaultId) return DefaultEntry();
                var found=Entries().SingleOrDefault(e=>e.Id==id);
                if (found==null) throw new IOException(Ui.Pick("找不到上次选择的机器人模型","Last selected robot model is missing"));
                return found;
            }
            if (profile==null) return DefaultEntry();
            string key=RobotProfile.LegacyModelKey(File.ReadAllText(profile));
            return key==null ? DefaultEntry() : Describe(key,CancellationToken.None);
        }

        internal ModelEntry[] Entries()
        {
            if (!Directory.Exists(folder)) return new ModelEntry[0];
            var entries=new List<ModelEntry>();
            foreach (var file in Directory.GetFiles(folder,"*.json")) {
                if (!ProfileStore.Same(Path.GetExtension(file),".json")) continue;
                string key=Path.GetFileNameWithoutExtension(file);
                try { entries.Add(Describe(key,CancellationToken.None)); }
                catch (Exception error) { entries.Add(new ModelEntry { Key=key, Name=key, Error=error.Message }); }
            }
            foreach (var duplicates in entries.Where(e=>e.Id!=null).GroupBy(e=>e.Id).Where(g=>g.Count()>1))
                foreach (var e in duplicates) {
                    e.Error=Ui.Pick("模型 ID 重复","Duplicate model ID");
                    e.Id=null;
                }
            return entries.OrderBy(e=>e.Imported).ThenBy(e=>e.Name).ToArray();
        }

        ModelEntry Describe(string key,CancellationToken token)
        {
            var m=ReadManifest(key,token);
            return new ModelEntry { Key=key, Name=m.DisplayName, Id=m.ModelId, Revision=m.Revision, Imported=m.Imported };
        }

        RobotModel ReadManifest(string key,CancellationToken token,bool builtin=false)
        {
            var bytes=CadImport.Read(builtin ? OverridePath : Manifest(key),ManifestLimit,token);
            RobotModel model;
            try {
                var serializer=new JavaScriptSerializer { MaxJsonLength=ManifestLimit, RecursionLimit=16 };
                var source=CadImport.Utf8.GetString(bytes);
                model=serializer.Deserialize<RobotModel>(source);
                if (source.Contains("\"Joints\"") || source.Contains("\"JointId\""))
                    MigrateParts(model,serializer.Deserialize<Dictionary<string,object>>(source));
                if (model==null) throw new FormatException();
                model.Revision=FieldAsset.Hash(bytes);
                // Pre-explicit manifests have no verified HardwareMap name.
                if (model.Bindings!=null) foreach (var b in model.Bindings) {
                    if (b==null || !String.IsNullOrWhiteSpace(b.Id) && !String.IsNullOrWhiteSpace(b.HardwareName)) continue;
                    if (String.IsNullOrWhiteSpace(b.Id)) b.Id=Guid.NewGuid().ToString("N");
                    b.HardwareName=null;
                    b.Enabled=false;
                }
                // Pre-ID v1 copies could share every node ID. Seed once from the
                // immutable file key and revision, then persist on the next write.
                if (model.ModelId==null && model.DisplayName==null) {
                    model.ModelId=FieldAsset.Hash(CadImport.Utf8.GetBytes(key.ToUpperInvariant()+model.Revision)).Substring(0,32);
                    model.DisplayName=key;
                }
                Guid guid;
                if (builtin) {
                    if (model.ModelId!=ModelEntry.DefaultId || model.Imported) throw new FormatException();
                } else {
                    if (!Guid.TryParseExact(model.ModelId,"N",out guid)) throw new FormatException();
                    model.ModelId=guid.ToString("N");
                }
                ProfileStore.ValidateName(model.DisplayName);
            } catch (InvalidDataException) { throw; }
            catch (Exception ex) {
                throw new InvalidDataException(Ui.Pick("模型清单损坏 ","Damaged model manifest ")+key,ex);
            }
            return model;
        }

        // Read-only compatibility boundary. Only translate unambiguous rest poses.
        // Never treat old node-local collider data or a missing target as a new part.
        static void MigrateParts(RobotModel model,Dictionary<string,object> source)
        {
            const string message="旧模型的安装偏移或映射需要人工核对，已保留原文件。 / Legacy mount or mapping needs review. Original preserved.";
            var targets=new Dictionary<string,string>();
            var disabled=new HashSet<string>();
            var mounts=new Dictionary<string,Dictionary<string,object>>();
            var children=new HashSet<string>();
            if (source.ContainsKey("Joints")) {
                foreach (Dictionary<string,object> item in (System.Collections.IEnumerable)source["Joints"]) {
                    string id=(string)item["Id"],child=(string)item["ChildId"];
                    RobotModel.Require(!targets.ContainsKey(id) && children.Add(child) &&
                        model.Nodes.Any(n=>n.Id==child && n.Parent!=null && n.Parent==(string)item["ParentId"]),message);
                    targets.Add(id,child);
                    mounts.Add(id,item);
                    if (item.ContainsKey("Enabled") && !(bool)item["Enabled"]) { disabled.Add(id); continue; }
                    if ((string)item["Type"]=="Fixed") {
                        foreach (string field in new[]{"Pivot","Rotation"})
                            if (item.ContainsKey(field)) foreach (var value in (System.Collections.IEnumerable)item[field])
                                RobotModel.Require(Convert.ToDouble(value)==0,message);
                    } else {
                        RobotModel.Require(((string)item["Type"]=="Revolute" || (string)item["Type"]=="Prismatic") &&
                            Convert.ToDouble(item["Initial"])==0 && Convert.ToDouble(item["Offset"])==0,message);
                    }
                }
            }
            if (source.ContainsKey("Bindings")) {
                int index=0;
                foreach (Dictionary<string,object> old in (System.Collections.IEnumerable)source["Bindings"]) {
                    var b=model.Bindings[index++];
                    if (!old.ContainsKey("JointId")) continue;
                    string key=(string)old["JointId"];
                    RobotModel.Require(key!=null && targets.ContainsKey(key) && (b.NodeId==null || b.NodeId==targets[key]),message);
                    b.NodeId=targets[key];
                    if (disabled.Contains(key)) b.Enabled=false;
                    if (b.Motor && !b.TicksPerRevolution.HasValue && old.ContainsKey("InputMax")) {
                        double span=Convert.ToDouble(old["InputMax"])-Convert.ToDouble(old["InputMin"]);
                        double travel=Convert.ToDouble(old["OutputMax"])-Convert.ToDouble(old["OutputMin"]);
                        RobotModel.Require(span>0 && travel>0,message);
                        if (span!=travel) b.TicksPerRevolution=360*span/travel;
                    }
                }
            }
            if (model.Drivetrain!=null) {
                int slot=0;
                var drive=(Dictionary<string,object>)source["Drivetrain"];
                foreach (Dictionary<string,object> old in (System.Collections.IEnumerable)drive["Wheels"]) {
                    var wheel=model.Drivetrain.Wheels[slot++];
                    if (!old.ContainsKey("JointId") || old["JointId"]==null) continue;
                    string key=(string)old["JointId"];
                    RobotModel.Require(targets.ContainsKey(key) && (wheel.NodeId==null || wheel.NodeId==targets[key]),message);
                    wheel.NodeId=targets[key];
                    if (disabled.Contains(key)) model.Drivetrain.Enabled=false;
                    if (model.Drivetrain.Enabled) {
                        var mount=mounts[key];
                        var node=model.Find(wheel.NodeId);
                        var center=((System.Collections.IEnumerable)mount["Pivot"]).Cast<object>().Select(v=>Convert.ToDouble(v)).ToArray();
                        RobotModel.Require(node.Parent==model.Drivetrain.ChassisId && center.Length==3 &&
                            Enumerable.Range(0,3).All(k=>Math.Abs(center[k]-node.Position[k])<1e-6),message);
                    }
                }
                Wiring.SyncWheels(model);
            }
        }

        static void PreserveLegacy(string path)
        {
            if (!File.Exists(path)) return;
            var bytes=CadImport.Read(path,ManifestLimit,CancellationToken.None);
            string source=CadImport.Utf8.GetString(bytes);
            if (!source.Contains("\"Joints\"") && !source.Contains("\"JointId\"")) return;
            string hash=FieldAsset.Hash(bytes);
            string backup=Path.Combine(Path.GetDirectoryName(path),hash+".bak");
            if (!File.Exists(backup)) File.Copy(path,backup);
            RobotModel.Require(FieldAsset.Hash(CadImport.Read(backup,ManifestLimit,CancellationToken.None))==hash,
                Ui.Pick("旧模型备份校验失败","Legacy model backup verification failed"));
        }

        static void CheckRevision(ModelEntry entry,RobotModel model)
        {
            if (model.ModelId!=entry.Id || entry.Revision!=model.Revision)
                throw new IOException(Ui.Pick("模型已在外部修改，请重新加载。","Model changed on disk. Reload it."));
        }

        internal ModelEntry Reload(ModelEntry entry,CancellationToken token)
        {
            if (entry.BuiltIn) return DefaultEntry();
            var latest=Describe(entry.Key,token);
            RobotModel.Require(latest.Id==entry.Id,Ui.Pick("模型已被替换","This model was replaced"));
            return latest;
        }

        internal RobotModel Load(ModelEntry entry,CancellationToken token)
        {
            if (entry.BuiltIn && !entry.Customized) {
                CheckDefault(entry);
                return DefaultRobotTemplate.Create(token);
            }
            var model=ReadManifest(entry.Key,token,entry.BuiltIn);
            CheckRevision(entry,model);
            model.Validate(false);
            long used=0;
            foreach (var n in model.Nodes.Where(n=>n.Asset!=null)) {
                token.ThrowIfCancellationRequested();
                CadMesh mesh;
                if (!model.Assets.TryGetValue(n.Asset,out mesh)) {
                    string file=Asset(n.Asset);
                    if (!File.Exists(file)) throw new FileNotFoundException(Ui.Pick("缺少网格文件 ","Missing mesh file ")+file);
                    var data=CadImport.Read(file,CadMesh.Limit-used,token);
                    mesh=CadMesh.Decode(data,n.Asset,used,token);
                    model.Assets.Add(mesh.Key,mesh);
                }
                used+=mesh.Cost;
                CadMesh.Budget(used);
            }
            if (entry.BuiltIn) MecanumInstall.Upgrade(model);
            model.Validate();
            CollisionScene.ValidateGeometry(model,token);
            return model;
        }

        FileStream Lock()
        {
            Directory.CreateDirectory(folder);
            return File.Open(Path.Combine(folder,"write.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        }

        internal void Retire(List<RobotDevice> removed,ProfileStore profiles)
        {
            using (Lock()) {
                foreach (var entry in Entries().Concat(new[]{DefaultEntry()})) {
                    if (entry.Error!=null || entry.BuiltIn && !entry.Customized) continue;
                    var model=ReadManifest(entry.Key,CancellationToken.None,entry.BuiltIn);
                    if (model.Bindings.RemoveAll(b=>removed.Any(d=>Wiring.Matches(b,d)))==0) continue;
                    Wiring.SyncWheels(model);
                    model.Validate(false);
                    string data=new JavaScriptSerializer { MaxJsonLength=ManifestLimit }.Serialize(model);
                    var bytes=CadImport.Utf8.GetBytes(data);
                    RobotModel.Require(bytes.Length<=ManifestLimit,"Wiring manifest too large");
                    var path=entry.BuiltIn ? OverridePath : Manifest(entry.Key);
                    PreserveLegacy(path);
                    ProfileStore.Write(path,data,true);
                    if (profiles.CurrentModel.Id==entry.Id) {
                        entry.Revision=FieldAsset.Hash(bytes);
                        profiles.CurrentModel=entry;
                    }
                }
            }
        }

        internal void Select(ModelEntry entry)
        {
            using (Lock()) {
                if (entry.BuiltIn) CheckDefault(entry);
                else CheckRevision(entry,ReadManifest(entry.Key,CancellationToken.None));
                ProfileStore.Write(Selection,entry.Id,true);
            }
        }

        internal void Delete(ModelEntry entry,bool current,ModelEntry replacement=null)
        {
            RobotModel.Require(!entry.BuiltIn && entry.Id!=null,Ui.Pick("此模型受保护","Protected model"));
            using (Lock()) {
                CheckRevision(entry,ReadManifest(entry.Key,CancellationToken.None));
                string path=Manifest(entry.Key);
                string previous=File.Exists(Selection) ? File.ReadAllText(Selection) : null;
                bool fallback=current || previous==entry.Id;
                if (fallback) {
                    if (replacement!=null) CheckDefault(replacement);
                    ProfileStore.Write(Selection,ModelEntry.DefaultId,true);
                }
                try { File.Delete(path); }
                catch {
                    if (fallback) {
                        if (previous==null) File.Delete(Selection);
                        else ProfileStore.Write(Selection,previous,true);
                    }
                    throw;
                }
            }
        }

        internal ModelEntry Save(string name,RobotModel model,ModelEntry previous,bool imported=false)
        {
            ProfileStore.ValidateName(name);
            model.Trim();
            model.Validate();
            CollisionScene.ValidateGeometry(model,CancellationToken.None);
            using (Lock()) {
                bool builtin=previous!=null && previous.BuiltIn;
                if (previous!=null) {
                    CheckRevision(previous,model);
                    if (builtin) {
                        RobotModel.Require(!imported && ProfileStore.Same(name,previous.Name),"Invalid default template update");
                        CheckDefault(previous);
                    } else CheckRevision(previous,ReadManifest(previous.Key,CancellationToken.None));
                }
                var others=Entries().Where(e=>previous==null || e.Id!=previous.Id).ToList();
                if (imported && previous==null) {
                    string stem=name.Substring(0,Math.Min(60,name.Length));
                    for (int suffix=2;others.Any(e=>ProfileStore.Same(e.Name,name));suffix++)
                        name=stem+" ("+suffix+")";
                }
                if (!builtin && others.Any(e=>ProfileStore.Same(e.Name,name)))
                    throw new IOException(Ui.Pick("模型已存在，请先打开或换一个名称。","Model exists. Open it or choose another name."));
                model.ModelId=previous==null ? Guid.NewGuid().ToString("N") : previous.Id;
                model.DisplayName=name;
                model.Imported=imported;
                string key=previous==null ? model.ModelId : previous.Key;
                var path=builtin ? OverridePath : Manifest(key);
                var json=new JavaScriptSerializer { MaxJsonLength=ManifestLimit }.Serialize(model);
                byte[] data=CadImport.Utf8.GetBytes(json);
                RobotModel.Require(data.Length<=ManifestLimit,Ui.Pick("模型清单过大","Manifest too large"));
                foreach (var mesh in model.Assets.Values) {
                    string file=Asset(mesh.Key);
                    if (File.Exists(file)) {
                        RobotModel.Require(FieldAsset.Hash(CadImport.Read(file,CadMesh.Limit,CancellationToken.None))==mesh.Key,
                            Ui.Pick("已保存的网格损坏 ","Damaged stored mesh ")+mesh.Key);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    string temp=Path.Combine(Path.GetDirectoryName(file),Guid.NewGuid().ToString("N")+".tmp");
                    try {
                        File.WriteAllBytes(temp,mesh.Bytes);
                        File.Move(temp,file);
                    } finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                // Publish the manifest last. Older models may still reference any mesh.
                if (previous!=null) PreserveLegacy(path);
                ProfileStore.Write(path,json,previous!=null);
                model.Revision=FieldAsset.Hash(data);
                return new ModelEntry { Key=key, Name=name, Id=model.ModelId, Imported=imported, Revision=model.Revision };
            }
        }
    }
}
