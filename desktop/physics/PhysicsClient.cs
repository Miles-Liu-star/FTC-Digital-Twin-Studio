using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace Studio
{
    internal sealed class PhysicsClient : IDisposable
    {
        internal readonly PhysicsAdapter Adapter = new PhysicsAdapter();
        readonly ConcurrentQueue<string> commands = new ConcurrentQueue<string>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly string host, rig;
        volatile bool closed;
        public volatile string Error;
        public PhysicsClient(string path,string config=null)
        {
            host = path;
            rig = config;
            new Thread(Run) { IsBackground = true, Name = "Physics snapshots" }.Start();
        }

        public void Post(string command)
        {
            commands.Enqueue(command);
            signal.Set();
        }

        void Run()
        {
            try
            {
                using (var process = Process.Start(new ProcessStartInfo(host,rig==null ? "playground" : "mecanum") {
                    UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true,
                    RedirectStandardInput=true, RedirectStandardError=true }))
                {
                    process.ErrorDataReceived += (sender,e) => { if (e.Data != null && Error == null) Error=e.Data; };
                    process.BeginErrorReadLine();
                    try
                    {
                        if (rig!=null) process.StandardInput.WriteLine(rig);
                        bool paused = false;
                        while (!closed)
                        {
                            string cmd;
                            if (!commands.TryDequeue(out cmd))
                            {
                                if (paused)
                                {
                                    if (process.HasExited) throw new InvalidOperationException("PhysicsHost disconnected.");
                                    signal.WaitOne(200);
                                    continue;
                                }
                                cmd = "run";
                            }
                            process.StandardInput.WriteLine(cmd);
                            var line = process.StandardOutput.ReadLineAsync();
                            if (!line.Wait(5000)) throw new TimeoutException("PhysicsHost timed out.");
                            if (line.Result == null) throw new InvalidOperationException("PhysicsHost disconnected.");
                            paused = Adapter.Publish(line.Result).Current.Paused;
                        }
                    }
                    finally
                    {
                        process.StandardInput.Close();
                        if (!process.WaitForExit(1500)) process.Kill();
                    }
                }
            }
            catch (Exception e) { if (Error == null) Error = e.Message; }
        }

        public void Dispose() { closed = true; signal.Set(); }
    }
}
