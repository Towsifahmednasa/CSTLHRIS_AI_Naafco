using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Responses;

#pragma warning disable OPENAI001 // The library still calls its Responses part experimental; OpenAI itself does not.

namespace Hrms.Assistant;

/// <summary>How the AI service is called.</summary>
public static class ModelClients
{
    public static OpenAIClient Service(AssistantOptions options, PipelineTransport? transport = null)
    {
        var settings = new OpenAIClientOptions { NetworkTimeout = TimeSpan.FromSeconds(90) };
        if (!string.IsNullOrEmpty(options.Endpoint))
            settings.Endpoint = new Uri(options.Endpoint);
        if (transport is not null)
            settings.Transport = transport;
        return new OpenAIClient(new ApiKeyCredential(options.ApiKey), settings);
    }

    public static IChatClient Chat(OpenAIClient service, AssistantOptions options)
    {
        // Other services seldom know more than chat completions. OpenAI's own reasoning models take tools only through the newer Responses API.
        var isOpenAi = string.IsNullOrEmpty(options.Endpoint);
        var client = isOpenAi ? service.GetResponsesClient().AsIChatClient(options.Model) : service.GetChatClient(options.Model).AsIChatClient();
        return client.AsBuilder().ConfigureOptions(chat =>
        {
            if (options.Effort is { } effort)
                chat.Reasoning ??= new() { Effort = effort };
            if (isOpenAi)
                // Questions hold data about people, so the service is asked not to keep them. The model's own thoughts then travel with the conversation, locked.
                chat.RawRepresentationFactory ??= _ => new CreateResponseOptions
                {
                    StoredOutputEnabled = false, IncludedProperties = { IncludedResponseProperty.ReasoningEncryptedContent },
                };
        }).Build();
    }
}
