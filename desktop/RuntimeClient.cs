using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Studio
{
    internal sealed class Mode
    {
        public string className { get; set; }
        public string name { get; set; }
        public string kind { get; set; }
        public string group { get; set; }
        public string Category {
            get {
                return kind == "Diagnostics" || String.Equals(group, "Test", StringComparison.OrdinalIgnoreCase)
                    ? "Test" : kind;
            }
        }
        public bool? supported { get; set; }
        public string reason { get; set; }

        public override string ToString()
        {
            return kind + "   /   " + name + (supported == false ? Ui.Pick("  （暂不支持）", " (unsupported)") : "");
        }
    }

    internal sealed class Device
    {
        public string type { get; set; }
        public double power { get; set; }
        public double velocity { get; set; }
        public int encoder { get; set; }
        public string direction { get; set; }
        public double? position { get; set; }
        public double? yaw { get; set; }
        public double? pitch { get; set; }
        public double? roll { get; set; }
        public double? yawRate { get; set; }
        public double? x { get; set; }
        public double? y { get; set; }
        public double? heading { get; set; }
        public string status { get; set; }
        public string mode { get; set; }
        public string source { get; set; }
        public string model { get; set; }
        public double voltage { get; set; }
        public bool pressed { get; set; }
        public bool lit { get; set; }
        public bool high { get; set; }
        public bool hasRange { get; set; }
        public double? distanceMm { get; set; }
        public int red { get; set; }
        public int green { get; set; }
        public int blue { get; set; }
        public int alpha { get; set; }
        public int colorNumber { get; set; }
    }

    internal sealed class ProfileInfo
    {
        public string[] hubs { get; set; }
    }

    internal sealed class ActuatorInfo
    {
        public string id { get; set; }
        public string name { get; set; }
        public string type { get; set; }
        public double? ticksPerRevolution { get; set; }
    }

    internal sealed class Reply
    {
        public string state { get; set; }
        public bool linear { get; set; }
        public string error { get; set; }
        public string errorCategory { get; set; }
        public string stage { get; set; }
        public string stackTrace { get; set; }
        public bool rejected { get; set; }
        public bool legal { get; set; }
        public double[] position { get; set; }
        public bool collisionApplied { get; set; }
        public int? hubCount { get; set; }
        public ProfileInfo profile { get; set; }
        public Mode[] opModes { get; set; }
        public long tick { get; set; }
        public double time { get; set; }
        public string[] telemetry { get; set; }
        public Dictionary<string, Device> hardware { get; set; }
        public Dictionary<string,double> outputs { get; set; }
        public ActuatorInfo[] actuators { get; set; }
        public Dictionary<string,string> bindingTargets { get; set; }
        public DriveInfo physics { get; set; }
        public string drivetrain { get; set; }
        public string[] unbound { get; set; }
        public string[] wiringWarnings { get; set; }
        public SensorView.Layout scene { get; set; }
        public SensorView.Pose pose { get; set; }
        public RuntimeDiagnostics diagnostics { get; set; }
    }

    // Store only the current run. Keep raw JSON, including fields not displayed
    // by the dashboard, and never offer a truncated recording for verification.
    internal sealed class ReplayBuffer
    {
        const int MaxBytes = 64 * 1024 * 1024;
        readonly List<byte[]> frames = new List<byte[]>();
        int bytes;
        public bool Full { get; private set; }

        public void Append(string request, string response)
        {
            if (Full) return;
            var line = request.Substring(0, request.Length - 1) + ",\"expected\":" + response + "}\n";
            var frame = Encoding.UTF8.GetBytes(line);
            if (frame.Length > MaxBytes - bytes) {
                Full = true;
                frames.Clear();
                return;
            }
            frames.Add(frame);
            bytes += frame.Length;
        }

        public void Save(string path)
        {
            if (Full || frames.Count == 0) throw new InvalidOperationException(Ui.Pick("没有完整的回放记录。", "No complete replay."));
            using (var file = File.Create(path))
                foreach (var frame in frames) file.Write(frame, 0, frame.Length);
        }
    }

    // One outstanding command per process. TeamCode can block forever, so all pipe
    // traffic runs off the dispatcher and the UI can terminate an unresponsive JVM.
    internal sealed class RuntimeClient : IDisposable
    {
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength=4*1024*1024 };
        readonly object requests = new object();
        double[][] bodies;
        object wiringSpec;
        readonly Process process;
        readonly StreamWriter input;
        readonly StreamReader output;
        readonly StringBuilder errors = new StringBuilder();
        volatile bool interrupted;
        public ReplayBuffer Recording { get; private set; }
        public event Action Exited;
        public bool Available { get { return !process.HasExited; } }

        public RuntimeClient(string java, string classpath, string project, string config)
        {
            var utf8 = new UTF8Encoding(false);
            var options = new ProcessStartInfo {
                FileName = java,
                Arguments = "-Dfile.encoding=UTF-8 -cp " + Quote(classpath)
                    + " studio.Main serve " + Quote(project ?? "") + " " + Quote(config ?? ""),
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = utf8, StandardErrorEncoding = utf8
            };
            options.EnvironmentVariables["FTC_PHYSICS_HOST"] = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,@"..\PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe"));
            process = Process.Start(options);
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs args) {
                if (args.Data == null) return;
                lock (errors) {
                    errors.AppendLine(args.Data);
                    if (errors.Length > 8192) errors.Remove(0, errors.Length - 8192);
                }
            };
            process.BeginErrorReadLine();
            input = new StreamWriter(process.StandardInput.BaseStream, utf8) { AutoFlush = true };
            output = process.StandardOutput;
            process.Exited += delegate {
                var callback = Exited;
                if (callback != null) callback();
            };
            process.EnableRaisingEvents = true;
        }

        static string Quote(string path)
        {
            // A trailing backslash must be doubled before the closing quote.
            if (path.IndexOf('"') >= 0) throw new ArgumentException(Ui.Pick("路径里不能包含双引号。", "Paths cannot contain double quotes."));
            return "\"" + path + new string('\\', path.Length - path.TrimEnd('\\').Length) + "\"";
        }

        public Task<Reply> Send(string command, object body, Dictionary<string, object> inputs = null, string target = null, double[] startPose = null)
        {
            if (command == "init") interrupted = false;
            return Task.Run(delegate {
                lock (requests) return Exchange(command,body,inputs,target,startPose);
            });
        }

        // Hold the pipe across validation and persistence so the clock cannot
        // advance on a tentative model. InterruptCallback still has its own lock.
        internal Task<Reply> ChangeCollision(double[][] next,Action persist,object nextWiring=null)
        {
            return Task.Run(delegate {
                lock (requests) {
                    var previous=bodies;
                    if (next==null && previous==null && wiringSpec==null && nextWiring==null) {
                        if (persist!=null) persist();
                        return null;
                    }
                    Reply result;
                    // A failed write must not remount a running arm at zero.
                    // Validate without side effects while the step pipe is held.
                    if (persist!=null && (wiringSpec!=null || nextWiring!=null)) {
                        Install(next,nextWiring,true);
                        persist();
                        result=Install(next,nextWiring);
                    } else {
                        result=Install(next,nextWiring);
                        try {
                            if (persist!=null) persist();
                        } catch {
                            try { Install(previous,wiringSpec); }
                            catch {
                                if (Available) process.Kill();
                                throw;
                            }
                            throw;
                        }
                    }
                    bodies=next;
                    wiringSpec=nextWiring;
                    return result;
                }
            });
        }

        Reply Install(double[][] geometry,object links,bool probe=false)
        {
            var reply=Exchange(probe ? "probe" : "collisions",new { cmd="collisions", bodies=geometry, wiringSpec=links,probe },null,null);
            if (!reply.collisionApplied) {
                string error=reply.error ?? "Runtime did not confirm collision geometry";
                if (error.Contains("overlaps the field"))
                    error=Ui.Pick("碰撞体在当前位置或复位原点与场地重叠。请移动机器人或调整模型。",
                        "Model overlaps the field at the current or reset pose. Move the robot or adjust the model.");
                throw new InvalidDataException(error);
            }
            return reply;
        }

        Reply Exchange(string command,object body,Dictionary<string,object> inputs,string target,double[] startPose = null)
        {
                var request = json.Serialize(body);
                if (startPose != null)
                    request = request.Substring(0, request.Length - 1) + ",\"startPose\":" + json.Serialize(startPose) + "}";
                if (target != null)
                    request = request.Substring(0, request.Length - 1) + ",\"className\":" + json.Serialize(target) + "}";
                if (inputs != null && inputs.Count > 0)
                    request = request.Substring(0, request.Length - 1) + ",\"inputs\":" + json.Serialize(inputs) + "}";
                lock (input) input.WriteLine(request);
                var line = output.ReadLine();
                if (line == null) {
                    lock (errors) throw new IOException(Ui.Pick("Java 进程已断开。\n", "Java disconnected.\n") + errors);
                }
                var reply = json.Deserialize<Reply>(line);
                if (reply == null || String.IsNullOrEmpty(reply.state))
                    throw new InvalidDataException(Ui.Pick("Java 进程未返回有效状态。", "Invalid Java response."));
                if (command=="testBinding" || command=="fieldEdit" || command=="probe") return reply;
                // Wall-clock LinearOpMode thread scheduling is not deterministic.
                if (interrupted || command == "reset" || command == "apply" || reply.state == "ERROR") Recording = null;
                else if (command == "init") Recording = reply.linear ? null : new ReplayBuffer();
                if (command=="init" && Recording!=null && (bodies!=null || wiringSpec!=null))
                    request=request.Substring(0,request.Length-1)+",\"bodies\":"+json.Serialize(bodies)+
                        ",\"wiringSpec\":"+json.Serialize(wiringSpec)+"}";
                if (command != "list" && command != "select" && command != "status" && Recording != null &&
                    (command!="collisions" || (reply.collisionApplied && (reply.state=="RUNNING" || reply.state=="INIT"))))
                    Recording.Append(request, line);
                return reply;
        }

        public void InterruptCallback()
        {
            interrupted = true;
            lock (input) input.WriteLine("{\"signal\":\"interrupt\"}");
        }

        public void Dispose()
        {
            try {
                if (!process.HasExited) process.Kill();
            } catch (InvalidOperationException) {
                // Process exited between HasExited and Kill.
            } finally { process.Dispose(); }
        }
    }
}
