using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Hrms.Assistant;
using Microsoft.Extensions.AI;

namespace Hrms.UnitTests;

public class ModelClientsTests
{
    private sealed class Service(params string[] answers) : HttpMessageHandler
    {
        public List<(string Path, JsonNode Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.RequestUri!.AbsolutePath, JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!));
            return new(HttpStatusCode.OK) { Content = new StringContent(answers[Seen.Count - 1], Encoding.UTF8, "application/json") };
        }

        // The handler has only an asynchronous side.
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) => SendAsync(request, ct).GetAwaiter().GetResult();
    }

    private static string Response(string output) => $$$"""
        {"id":"resp_1","object":"response","created_at":1,"status":"completed","model":"m","parallel_tool_calls":true,"tool_choice":"auto","tools":[],
         "output":[{{{output}}}],"usage":{"input_tokens":5,"input_tokens_details":{"cached_tokens":0},"output_tokens":5,"output_tokens_details":{"reasoning_tokens":1},"total_tokens":10}}
        """;

    [Fact]
    public async Task OpenAi_is_asked_not_to_keep_anything_and_gets_its_thoughts_back_with_the_answer_of_a_tool()
    {
        var service = new Service(
            Response("""{"type":"reasoning","id":"rs_1","summary":[],"encrypted_content":"LOCKED"},{"type":"function_call","id":"fc_1","call_id":"call_1","name":"days_left","arguments":"{}","status":"completed"}"""),
            Response("""{"type":"message","id":"msg_1","role":"assistant","status":"completed","content":[{"type":"output_text","text":"You have 12 days.","annotations":[]}]}"""));
        var options = new AssistantOptions { Model = "m", ApiKey = "k", Effort = ReasoningEffort.Low };
        using var chat = ModelClients.Chat(ModelClients.Service(options, new HttpClientPipelineTransport(new HttpClient(service))), options)
            .AsBuilder().UseFunctionInvocation().Build();

        var answer = await chat.GetResponseAsync("How many days?", new ChatOptions { MaxOutputTokens = 100, Tools = [AIFunctionFactory.Create(() => 12, "days_left")] });

        Assert.Equal("You have 12 days.", answer.Text);
        Assert.Equal(20, answer.Usage!.TotalTokenCount);
        Assert.Equal(2, service.Seen.Count);
        Assert.All(service.Seen, s =>
        {
            Assert.EndsWith("/responses", s.Path);
            Assert.False((bool)s.Body["store"]!);
            Assert.Equal("low", (string)s.Body["reasoning"]!["effort"]!);
            Assert.Null(s.Body["previous_response_id"]);
        });
        var second = service.Seen[1].Body["input"]!.ToJsonString();
        Assert.Contains("LOCKED", second);
        Assert.Contains("function_call_output", second);
    }

    [Fact]
    public async Task Another_service_is_asked_by_chat_completions_and_hears_nothing_of_effort_unless_set()
    {
        var service = new Service("""{"id":"c","object":"chat.completion","created":1,"model":"m","choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"Yes."}}]}""");
        var options = new AssistantOptions { Model = "m", ApiKey = "k", Endpoint = "http://models.example/v1" };
        using var chat = ModelClients.Chat(ModelClients.Service(options, new HttpClientPipelineTransport(new HttpClient(service))), options);
        Assert.Equal("Yes.", (await chat.GetResponseAsync("?")).Text);
        var (path, body) = Assert.Single(service.Seen);
        Assert.Equal("/v1/chat/completions", path);
        Assert.Null(body["reasoning_effort"]);
    }
}
