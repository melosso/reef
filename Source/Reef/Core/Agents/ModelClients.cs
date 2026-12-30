using System.ClientModel;
using System.ClientModel.Primitives;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;
using Reef.Core.Agents.Models;
using Reef.Core.Secrets.Models;
using Reef.Core.Workflows.Exceptions;

namespace Reef.Core.Agents;

// Connects to a model provider with a saved secret
public sealed class ModelClients
{
    private const int AnthropicOutputTokens = 16_000;
    // A redirect would send the key to another host
    private readonly SocketsHttpHandler _handler = new() { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };

    public IChatClient Chat(HttpSecret secret, ModelProvider provider, string model, TimeSpan timeout) => provider.Anthropic
        ? AnthropicClient(secret, provider, timeout).AsIChatClient(model, AnthropicOutputTokens)
        : OpenAiClient(secret, provider, timeout).GetChatClient(model).AsIChatClient();

    public async Task<List<string>> ModelsAsync(HttpSecret secret, CancellationToken ct)
    {
        var (provider, timeout) = (ModelProviders.Find(secret.Host), TimeSpan.FromSeconds(10));
        if (!provider.Anthropic)
            return [.. (await OpenAiClient(secret, provider, timeout).GetOpenAIModelClient().GetModelsAsync(ct)).Value.Select(m => m.Id).Order()];
        var models = new List<string>();
        await foreach (var model in (await AnthropicClient(secret, provider, timeout).Models.List(cancellationToken: ct)).Paginate(ct))
            models.Add(model.ID);
        return models;
    }

    private AnthropicClient AnthropicClient(HttpSecret secret, ModelProvider provider, TimeSpan timeout) =>
        new() { ApiKey = Key(secret), BaseUrl = secret.Host + provider.Path, HttpClient = Http(), Timeout = timeout };

    private OpenAIClient OpenAiClient(HttpSecret secret, ModelProvider provider, TimeSpan timeout)
    {
        var http = Http();
        if (secret.Type == SecretTypes.ApiKey)
            http.DefaultRequestHeaders.TryAddWithoutValidation(secret.KeyName!, secret.Value);
        return new(new ApiKeyCredential(Key(secret)), new OpenAIClientOptions
        {
            Endpoint = new Uri(secret.Host + provider.Path), NetworkTimeout = timeout, Transport = new HttpClientPipelineTransport(http)
        });
    }

    private HttpClient Http() => new(_handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };

    private static string Key(HttpSecret secret) => secret.Type is SecretTypes.Bearer or SecretTypes.ApiKey
        ? secret.Value
        : throw new NodeExecutionException("Select a secret of type Bearer token or API key in a header");
}
