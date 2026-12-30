using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Reef.Core.Models;

namespace Reef.Core.Parsers;

internal sealed class MarkItDownImportParser(string executable = "markitdown") : IImportParser
{
    internal static async Task<bool> ProbeAsync(CancellationToken ct)
    {
        using var input = new MemoryStream("<!DOCTYPE html><html><body><h1>Reef</h1></body></html>"u8.ToArray());
        var row = await new MarkItDownImportParser().ParseAsync(input, new(), ct).SingleAsync(ct);
        return row.Columns["markdown"] is string output && output.Trim() == "# Reef";
    }

    public async IAsyncEnumerable<ParsedRow> ParseAsync(Stream content, ImportFormatConfig config, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        ApplyMinimalEnvironment(start);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("Install Microsoft MarkItDown and put markitdown on the Reef service PATH", ex);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        string markdown;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            await using (var input = process.StandardInput.BaseStream)
                await content.CopyToAsync(input, token);
            await process.WaitForExitAsync(token);
            markdown = await output;
            await errors;
            if (process.ExitCode != 0)
                throw new InvalidDataException($"MarkItDown could not convert the file (exit code {process.ExitCode}). Check the file type and installed MarkItDown extras.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("MarkItDown conversion exceeded two minutes");
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        yield return new ParsedRow { LineNumber = 1, Columns = { ["markdown"] = markdown } };
    }

    // Excludes Reef settings and keys from the child process
    private static void ApplyMinimalEnvironment(ProcessStartInfo start)
    {
        start.Environment.Clear();
        string[] kept = OperatingSystem.IsWindows() ? ["PATH", "SystemRoot"] : ["PATH"];
        foreach (var name in kept)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
                start.Environment[name] = value;
        }
    }
}
