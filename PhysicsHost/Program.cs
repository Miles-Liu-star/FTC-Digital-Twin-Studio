using System.Globalization;
using PhysicsHost.Tests;
using PhysicsHost.Diagnostics;
using PhysicsHost.Communication;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
try
{
    switch (args)
    {
        case ["drive"]:
            DriveStream.Run();
            break;
        case ["serve", var pipe]:
            using (var stop = new CancellationTokenSource())
            {
                Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
                try { await PhysicsServer.RunAsync(pipe, stop.Token); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            break;
        case ["ipc-test"]:
            await PipeTest.RunAsync();
            break;
        case ["stage1-benchmark"]:
        case ["stage1-benchmark", _]:
            PhysicsDiagnostics.Benchmark(args.Length == 2 ? int.Parse(args[1]) : 15, stage1:true);
            break;
        case ["benchmark"]:
        case ["benchmark", _]:
            PhysicsDiagnostics.Benchmark(args.Length == 2 ? int.Parse(args[1]) : 15);
            break;
        case ["scene-export", var output]:
            PhysicsHost.Physics.SceneFile.Export(output);
            break;
        case ["scene-run", var input, var steps]:
            PhysicsHost.Physics.SceneFile.Run(input,int.Parse(steps));
            break;
        case ["contact-probe"]:
            RenderStream.Run(true,true);
            break;
        case ["mecanum"]:
            RenderStream.Run(true);
            break;
        case ["playground"]:
            RenderStream.Run();
            break;
        case ["render-sample"]:
            RenderStream.Sample();
            break;
        case ["stage2-compare", var directory]:
            Stage2Tests.Compare(directory);
            break;
        case ["stage2-test"]:
            Stage2Tests.Run();
            break;
        case ["stage1-test"]:
            Stage1Tests.Run();
            break;
        case ["test"]:
            PhysicsTests.FallingBody();
            PhysicsTests.Collision();
            PhysicsTests.ContactData();
            PhysicsTests.Clock();
            break;
        default:
            Console.Error.WriteLine("PhysicsHost test | benchmark [secondsPerGroup] | serve <pipeName> | ipc-test | " +
                "stage1-test | stage2-test | stage2-compare <hullDirectory> | stage1-benchmark [secondsPerGroup] | drive | mecanum | contact-probe | playground | render-sample | scene-export <newFile> | scene-run <file> <steps>");
            return 2;
    }
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e);
    return 1;
}
