using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Studio
{
    // Single owner of the JSONL stream. Java advances the session clock. PhysicsHost
    // owns powered CAD chassis dynamics. Rendering consumes a lossy mailbox, replay does not.
    internal sealed class SimulationRuntime : IDisposable
    {
        readonly RuntimeClient transport;
        readonly Func<object> samplePads;
        readonly Func<Dictionary<string,object>> takeInputs;
        Task worker = Task.FromResult(0);
        volatile bool running;
        Reply latest;
        long completedTick;
        Exception failure;

        public SimulationRuntime(string java, string cp, string project, string config,
            Func<object> samplePads, Func<Dictionary<string,object>> takeInputs)
        {
            this.samplePads = samplePads;
            this.takeInputs = takeInputs;
            transport = new RuntimeClient(java, cp, project, config);
        }

        public event Action Exited {
            add { transport.Exited += value; }
            remove { transport.Exited -= value; }
        }
        public bool Available { get { return transport.Available; } }
        public ReplayBuffer Recording { get { return transport.Recording; } }
        public void InterruptCallback() { transport.InterruptCallback(); }
        internal Task<Reply> FieldQuery(double[] startPose,double[][] pieces,int moving,double[] target)
        {
            return transport.Send("fieldEdit",new { cmd="fieldEdit",startPose,pieces,moving,target });
        }
        internal Task<Reply> TestBinding(RobotModel draft,string id)
        {
            return transport.Send("testBinding",new { cmd="testBinding",bodies=(object)null,
                wiringSpec=WiringProtocol.Encode(draft),bindingId=id });
        }
        internal Task<Reply> ChangeCollision(double[][] bodies,Action persist,object wiringSpec=null)
        {
            return transport.ChangeCollision(bodies,persist,wiringSpec);
        }
        internal long LastCompletedTick { get { return Interlocked.Read(ref completedTick); } }
        internal Reply Latest { get { return Volatile.Read(ref latest); } }

        public Reply Take()
        {
            var error = Interlocked.Exchange(ref failure, null);
            if (error != null) throw error;
            return Interlocked.Exchange(ref latest, null);
        }

        // Explicit lifecycle commands drain the outstanding sample before
        // writing to the pipe. A terminal sample takes priority over stale UI.
        public async Task<Reply> Send(string command, object body,
            Dictionary<string,object> inputs = null, string target = null, double[] startPose = null)
        {
            running = false;
            await worker.ConfigureAwait(false);
            var last = Take();
            if (last != null && command != "reset" &&
                (last.rejected || last.state == "ERROR" || last.state == "STOPPED")) return last;
            return await transport.Send(command, body, inputs, target, startPose).ConfigureAwait(false);
        }

        public void Run(bool advance)
        {
            if (running) return;
            running = true;
            worker = Task.Run(async delegate {
                var clock = Stopwatch.StartNew();
                int period = advance ? 20 : 100;
                long next = period;
                try {
                    while (running) {
                        long wait = next - clock.ElapsedMilliseconds;
                        if (wait > 0) await Task.Delay((int)wait).ConfigureAwait(false);
                        if (!running) return;
                        next = Math.Max(next + period, clock.ElapsedMilliseconds + 1);
                        var frame = advance
                            ? await transport.Send("step", samplePads(), takeInputs()).ConfigureAwait(false)
                            : await transport.Send("status", new { cmd = "status" }).ConfigureAwait(false);
                        Interlocked.Exchange(ref completedTick, frame.tick);
                        Interlocked.Exchange(ref latest, frame);
                        if (frame.rejected || (frame.state != "INIT" && frame.state != "RUNNING")) return;
                    }
                } catch (Exception error) {
                    Interlocked.Exchange(ref failure, error);
                }
            });
        }

        public void Dispose()
        {
            running = false;
            transport.Dispose();
        }
    }
}
