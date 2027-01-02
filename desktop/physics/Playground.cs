using System;
using System.IO;

namespace Studio
{
    internal static class Playground
    {
        [STAThread]
        static int Main(string[] args)
        {
            var host = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                @"..\PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe"));
            try
            {
                if (args.Length == 1 && args[0] == "--test") { PhysicsAdapter.Test(host); return 0; }
                if (args.Length==3 && args[0]=="--model-check") { MecanumCheck.Check(args[1],args[2]); return 0; }
                if (args.Length==2 && args[0]=="--export-drive") {
                    var library=MecanumStand.Library();
                    var model=library.Load(library.DefaultEntry(),System.Threading.CancellationToken.None);
                    model.Drivetrain.Enabled=true; // In-memory acceptance copy only.
                    var snapshot=new { bodies=CollisionScene.Runtime(model), wiringSpec=WiringProtocol.Encode(model) };
                    File.WriteAllText(args[1],new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(snapshot));
                    return 0;
                }
                if (args.Length==3 && (args[0]=="--bio-wired" || args[0]=="--bio-swap")) {
                    var m=BioRig.Wired(RobotProfile.Parse(File.ReadAllText(args[1])));
                    var store=new ProfileStore(null,false,Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).Models;
                    var swap=args[0]=="--bio-swap";
                    var saved=store.Save("BioBuzz",swap ? BioCheck.Swap(m,Path.GetDirectoryName(Path.GetFullPath(args[2]))) : m,null);
                    var reload=store.Load(saved,System.Threading.CancellationToken.None);
                    if (swap) BioCheck.CheckSwap(m,reload);
                    var snapshot=new { bodies=CollisionScene.Runtime(reload),wiringSpec=WiringProtocol.Encode(reload) };
                    File.WriteAllText(args[2],new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(snapshot));
                    return 0;
                }
                if (args.Length==2 && args[0]=="--bio-rig") {
                    var m=DefaultRobotTemplate.Create(System.Threading.CancellationToken.None);
                    File.WriteAllText(args[1],MecanumStand.Build(m,false,0,0).Json);
                    return 0;
                }
                if (args.Length==2 && args[0]=="--bio-model") {
                    BioCheck.Run(args[1]);
                    return 0;
                }
                var view = new PlaygroundView(host);
                if (args.Length==2 && args[0]=="--stage4") return view.CaptureBio(args[1]);
                if (args.Length==2 && args[0]=="--stage3") return view.CaptureDrive(args[1]);
                if (args.Length==2 && args[0]=="--stage2") return view.CaptureRig(args[1]);
                return args.Length == 2 && args[0] == "--capture" ? view.Capture(args[1]) : view.Run();
            }
            catch (Exception ex)
            {
                for (; ex != null; ex = ex.InnerException) Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message + " " + ex.StackTrace);
                return 1;
            }
        }
    }
}
