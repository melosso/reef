using System.Text.Json;
using Jint;
using Jint.Runtime;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public static class CodeSandbox
{
    private const long MemoryLimit = 512L * 1024 * 1024;
    private const uint MaxArraySize = 10_000_000;
    private const int MaxNesting = 250;
    private const string HostSource = "reef";

    // pairedItem.item is the number of the input row
    private const string Prelude = """
        var items = JSON.parse(reefInput).map((json, item) => ({ json, pairedItem: { item } }));
        var item = items[0];
        var $json = item?.json;
        var $input = { all: () => items, first: () => items[0], last: () => items[items.length - 1], item };
        var console = Object.fromEntries(['log', 'warn', 'error', 'info', 'debug', 'trace', 'dir', 'table', 'assert', 'time', 'timeEnd', 'group', 'groupEnd'].map(name => [name, () => {}]));
        delete globalThis.reefInput;
        var reefResult = (() => {
          const { stringify } = JSON, { isArray } = Array, { keys } = Object;
          const isObject = value => typeof value === 'object' && value !== null && !isArray(value) && !(value instanceof Date) && !(value instanceof Promise);
          const itemKeys = ['json', 'binary', 'pairedItem', 'error', 'index'];
          return result => {
            const list = result === null ? [] : isArray(result) ? result : [result];
            const wrapped = list.some(row => isObject(row) && isObject(row.json));
            const rows = [];
            for (let i = 0; i < list.length; i++) {
              const row = list[i];
              if (!isObject(row)) throw new Error('The code must return a list of objects, one per row');
              if (!wrapped) { rows[i] = { json: row }; continue; }
              if (!isObject(row.json)) throw new Error(`Row ${i + 1} has no 'json' object`);
              const extra = keys(row).find(key => !itemKeys.includes(key));
              if (extra !== undefined) throw new Error(`Row ${i + 1} has the property '${extra}' outside 'json'. Add it to 'json'`);
              rows[i] = { json: row.json, source: row.pairedItem?.item ?? row.pairedItem };
            }
            return stringify(rows);
          };
        })();
        """;

    private static readonly JsonSerializerOptions RowJson = new() { Converters = { new ExactNumberConverter<long>(), new ExactNumberConverter<ulong>(), new ExactNumberConverter<decimal>() } };

    // Exchanges text with the engine. A .NET object in the engine is a security risk
    public static List<CodeRow> Run(string code, IReadOnlyList<Dictionary<string, object?>> rows, int timeoutSeconds, CancellationToken ct)
    {
        try
        {
            using var memory = new CodeMemoryLimit(MemoryLimit);
            using var engine = new Jint.Engine(options =>
            {
                options.Constraint(memory).TimeoutInterval(TimeSpan.FromSeconds(timeoutSeconds)).CancellationToken(ct).DisableStringCompilation();
                // Atomics.wait blocks the thread and ignores every limit
                options.AgentCanSuspend = false;
                options.Constraints.MaxArraySize = MaxArraySize;
                options.Constraints.StackOverflowGuard = true;
                options.Constraints.RegexTimeout = TimeSpan.FromSeconds(Math.Min(timeoutSeconds, 10));
            });
            engine.SetValue("reefInput", JsonSerializer.Serialize(rows, RowJson));
            engine.Execute(Prelude, HostSource);
            var output = engine.Evaluate($"reefResult(function () {{ {code}\n}}())", "code");
            if (!output.IsString())
                throw new NodeExecutionException("The code must return a list of objects, one per row");
            using var document = JsonDocument.Parse(output.AsString(), new JsonDocumentOptions { MaxDepth = MaxNesting + 2 });
            return [.. document.RootElement.EnumerateArray().Select(Row)];
        }
        catch (JavaScriptException ex)
        {
            throw new NodeExecutionException(ex.Location.SourceFile == HostSource || ex.Location.Start.Line < 1 ? ex.Message : $"{ex.Message} [line {ex.Location.Start.Line}]");
        }
        catch (Exception ex) when (ex is TimeoutException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            throw new NodeExecutionException($"Timeout after {timeoutSeconds} s");
        }
        catch (Exception ex) when (ex is MemoryLimitExceededException or OutOfMemoryException)
        {
            throw new NodeExecutionException($"Memory limit of {MemoryLimit / 1024 / 1024} MB exceeded");
        }
        catch (ExecutionCanceledException)
        {
            throw new OperationCanceledException(ct);
        }
        catch (JsonException)
        {
            throw new NodeExecutionException($"Invalid rows. The maximum nesting depth is {MaxNesting} levels");
        }
    }

    private static CodeRow Row(JsonElement row) =>
        new((Dictionary<string, object?>)JsonItems.Value(row.GetProperty("json"))!, row.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Number && source.TryGetInt32(out var index) ? index : null);
}
