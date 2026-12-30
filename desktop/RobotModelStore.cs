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
        internal string Label { get { return BuiltIn ? Ui.Pick("默认机器人","Default Robot") : Name; } }
        public override string ToString() { return Label; }
    }

    internal sealed class RobotModelStore
    {
        internal readonly ModelEntry Default=new ModelEntry { Id=ModelEntry.DefaultId };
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
                if (id==ModelEntry.DefaultId) return Default;
                var found=Entries().SingleOrDefault(e=>e.Id==id);
                if (found==null) throw new IOException(Ui.Pick("找不到上次选择的机器人模型","Last selected robot model is missing"));
                return found;
            }
            if (profile==null) return Default;
            string key=RobotProfile.LegacyModelKey(File.ReadAllText(profile));
            return key==null ? Default : Describe(key,CancellationToken.None);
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

        RobotModel ReadManifest(string key,CancellationToken token)
        {
            var bytes=CadImport.Read(Manifest(key),ManifestLimit,token);
            RobotModel model;
            try {
                model=new JavaScriptSerializer { MaxJsonLength=ManifestLimit, RecursionLimit=16 }
                    .Deserialize<RobotModel>(CadImport.Utf8.GetString(bytes));
                if (model==null) throw new FormatException();
                model.Revision=FieldAsset.Hash(bytes);
                // Pre-ID v1 copies could share every node ID. Seed once from the
                // immutable file key and revision, then persist on the next write.
                if (model.ModelId==null && model.DisplayName==null) {
                    model.ModelId=FieldAsset.Hash(CadImport.Utf8.GetBytes(key.ToUpperInvariant()+model.Revision)).Substring(0,32);
                    model.DisplayName=key;
                }
                Guid guid;
                if (!Guid.TryParseExact(model.ModelId,"N",out guid)) throw new FormatException();
                model.ModelId=guid.ToString("N");
                ProfileStore.ValidateName(model.DisplayName);
            } catch (Exception ex) {
                throw new InvalidDataException(Ui.Pick("模型清单损坏 ","Damaged model manifest ")+key,ex);
            }
            return model;
        }

        static void CheckRevision(ModelEntry entry,RobotModel model)
        {
            if (model.ModelId!=entry.Id || entry.Revision!=model.Revision)
                throw new IOException(Ui.Pick("模型已在外部修改，请重新加载。","Model changed on disk. Reload it."));
        }

        internal ModelEntry Reload(ModelEntry entry,CancellationToken token)
        {
            var latest=Describe(entry.Key,token);
            RobotModel.Require(latest.Id==entry.Id,Ui.Pick("模型已被替换","This model was replaced"));
            return latest;
        }

        internal RobotModel Load(ModelEntry entry,CancellationToken token)
        {
            var model=ReadManifest(entry.Key,token);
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
            model.Validate();
            CollisionScene.ValidateGeometry(model,token);
            return model;
        }

        FileStream Lock()
        {
            Directory.CreateDirectory(folder);
            return File.Open(Path.Combine(folder,"write.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        }

        internal void Select(ModelEntry entry)
        {
            using (Lock()) {
                if (!entry.BuiltIn) CheckRevision(entry,ReadManifest(entry.Key,CancellationToken.None));
                ProfileStore.Write(Selection,entry.Id,true);
            }
        }

        internal void Delete(ModelEntry entry,bool current)
        {
            RobotModel.Require(!entry.BuiltIn && entry.Id!=null,Ui.Pick("此模型受保护","Protected model"));
            using (Lock()) {
                CheckRevision(entry,ReadManifest(entry.Key,CancellationToken.None));
                string path=Manifest(entry.Key);
                string previous=File.Exists(Selection) ? File.ReadAllText(Selection) : null;
                bool fallback=current || previous==entry.Id;
                if (fallback) ProfileStore.Write(Selection,ModelEntry.DefaultId,true);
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
                if (previous!=null) {
                    CheckRevision(previous,model);
                    CheckRevision(previous,ReadManifest(previous.Key,CancellationToken.None));
                }
                var others=Entries().Where(e=>previous==null || e.Id!=previous.Id).ToList();
                if (imported && previous==null) {
                    string stem=name.Substring(0,Math.Min(60,name.Length));
                    for (int suffix=2;others.Any(e=>ProfileStore.Same(e.Name,name));suffix++)
                        name=stem+" ("+suffix+")";
                }
                if (others.Any(e=>ProfileStore.Same(e.Name,name)))
                    throw new IOException(Ui.Pick("模型已存在，请先打开或换一个名称。","Model exists. Open it or choose another name."));
                model.ModelId=previous==null ? Guid.NewGuid().ToString("N") : previous.Id;
                model.DisplayName=name;
                model.Imported=imported;
                string key=previous==null ? model.ModelId : previous.Key;
                var path=Manifest(key);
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
                ProfileStore.Write(path,json,previous!=null);
                model.Revision=FieldAsset.Hash(data);
                return new ModelEntry { Key=key, Name=name, Id=model.ModelId, Imported=imported, Revision=model.Revision };
            }
        }
    }
}
