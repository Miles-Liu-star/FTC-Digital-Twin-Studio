using System.IO.Pipes;
using System.Text.Json;
using PhysicsHost.Physics;

namespace PhysicsHost.Communication;

internal static class PhysicsServer
{
    public static async Task RunAsync(string name, CancellationToken stop)
    {
        using var world = new PhysicsWorld();
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        Console.Error.WriteLine($"Ready: {name}, protocol {PhysicsProtocol.Version}");
        while (!stop.IsCancellationRequested)
        {
            await pipe.WaitForConnectionAsync(stop);
            bool shutdown = false;
            try
            {
                // One request at a time. No timer or render thread can advance this world.
                while (true)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    byte[]? bytes = await PhysicsProtocol.ReadAsync(pipe, timeout.Token);
                    if (bytes == null) break;
                    Reply reply = PhysicsProtocol.Dispatch(bytes, world);
                    await PhysicsProtocol.WriteAsync(pipe,
                        JsonSerializer.SerializeToUtf8Bytes(reply, PhysicsProtocol.Json), timeout.Token);
                    if (reply.Status == "bye")
                    {
                        shutdown = true;
                        return;
                    }
                }
            }
            catch (InvalidDataException) { Console.Error.WriteLine("Invalid frame size"); }
            catch (IOException e) { Console.Error.WriteLine($"Pipe closed: {e.Message}"); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                Console.Error.WriteLine("Client timed out");
            }
            finally
            {
                // DisconnectNamedPipe discards unread bytes. Let disposal close the final reply.
                if (!shutdown) pipe.Disconnect();
                Console.Error.WriteLine($"Disconnected at step {world.Steps}");
            }
        }
    }
}
