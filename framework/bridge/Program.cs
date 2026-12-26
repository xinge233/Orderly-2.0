using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

try
{
    var parts = Environment.GetEnvironmentVariable("ORDERLY_PAIR")?.Split('.');
    if (parts?.Length != 3 || !int.TryParse(parts[0], out var host) ||
        !Guid.TryParseExact(parts[1], "N", out var id) || !Guid.TryParseExact(parts[2], "N", out var key))
        throw new InvalidDataException();
    Environment.SetEnvironmentVariable("ORDERLY_PAIR", null);
    using var pipe = new NamedPipeClientStream(".", $"Orderly-{id:N}", PipeDirection.InOut,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    await pipe.ConnectAsync(3000);
    if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid != host)
        throw new UnauthorizedAccessException();
    await pipe.WriteAsync(key.ToByteArray());
    // stdin may be a blocking Windows console handle. EOF on either side closes the entire pairing.
    var upload = Task.Run(() => Console.OpenStandardInput().CopyToAsync(pipe));
    var download = pipe.CopyToAsync(Console.OpenStandardOutput());
    await await Task.WhenAny(upload, download);
    return 0;
}
catch
{
    Console.Error.WriteLine("Orderly bridge unavailable. Open the workbench and request a new pairing.");
    return 1;
}

[DllImport("kernel32.dll")]
static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
