using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Assistant;

public enum Rating { Good, Bad }

/// <summary>One question and its answer. Kept on the server, so that nobody can put words in the assistant's mouth.</summary>
public sealed class AssistantTurn : TenantEntity
{
    private AssistantTurn() { }

    public AssistantTurn(Guid conversationId, string userId, string question, DateTimeOffset at) =>
        (ConversationId, UserId, Question, At) = (conversationId, userId, question, at);

    public Guid ConversationId { get; private set; }
    public string UserId { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
    [Sensitive] public string Question { get; private set; } = "";
    [Sensitive] public string? Answer { get; private set; }

    /// <summary>The specialists that answered.</summary>
    public List<string> Agents { get; private set; } = [];

    /// <summary>What was looked up for the answer, in order.</summary>
    [Sensitive] public List<ToolUse> Tools { get; private set; } = [];

    /// <summary>The passages that the answer points at.</summary>
    public List<AssistantSource> Sources { get; private set; } = [];

    /// <summary>Forms that were filled in for the person to check and send.</summary>
    [Sensitive] public List<AssistantForm> Forms { get; private set; } = [];
    public string? AgentVersion { get; private set; }
    public string? Model { get; private set; }
    public long Tokens { get; private set; }
    public int Milliseconds { get; private set; }
    public Rating? Rating { get; private set; }

    /// <summary>Written for HR, so HR can read it.</summary>
    public string? RatingComment { get; private set; }

    public void Finish(string answer, List<string> agents, List<ToolUse> tools, List<AssistantSource> sources, List<AssistantForm> forms, string agentVersion, string? model, int milliseconds) =>
        (Answer, Agents, Tools, Sources, Forms, AgentVersion, Model, Milliseconds) = (answer, agents, tools, sources, forms, agentVersion, model, milliseconds);

    public void Spend(long tokens) => Tokens += tokens;

    public void Rate(Rating rating, string? comment)
    {
        if (comment?.Length > 500)
            throw new DomainException("assistant.comment", "The comment may hold 500 characters.");
        (Rating, RatingComment) = (rating, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim());
    }
}

public sealed record ToolUse(string Name, string Arguments, bool Refused);

/// <summary>Any task the model did for somebody, with what is needed to look at it again later.</summary>
public sealed class AssistantDraft : TenantEntity
{
    private AssistantDraft() { }

    public AssistantDraft(string kind, Guid subjectId, string userId, string version, string input, string output, string? model, long tokens, DateTimeOffset at) =>
        (Kind, SubjectId, UserId, Version, Input, Output, Model, Tokens, At) = (kind, subjectId, userId, version, input, output, model, tokens, at);

    public string Kind { get; private set; } = "";
    public Guid SubjectId { get; private set; }
    public string UserId { get; private set; } = "";
    public string Version { get; private set; } = "";
    [Sensitive] public string Input { get; private set; } = "";
    [Sensitive] public string Output { get; private set; } = "";
    public string? Model { get; private set; }
    public long Tokens { get; private set; }
    public DateTimeOffset At { get; private set; }
}

/// <summary>What a customer changed about one specialist. Without a row it works as delivered.</summary>
public sealed class AgentSetting(string agentKey) : TenantEntity
{
    public string AgentKey { get; private set; } = agentKey;
    public bool IsEnabled { get; private set; } = true;

    /// <summary>Added after the built-in instructions, which always win.</summary>
    public string? ExtraInstructions { get; private set; }
    public int Revision { get; private set; }

    public void Set(bool isEnabled, string? extra)
    {
        if (extra?.Length > 2000)
            throw new DomainException("assistant.instructions", "The instructions may hold 2000 characters.");
        (IsEnabled, ExtraInstructions) = (isEnabled, string.IsNullOrWhiteSpace(extra) ? null : extra.Trim());
        Revision++;
    }
}

public sealed record CheckResult(string Case, bool Passed, string Question, string Answer);

/// <summary>One run of the built-in test questions against the model in use.</summary>
public sealed class AssistantCheck(string model, string byName, DateTimeOffset at, List<CheckResult> results) : TenantEntity
{
    public string Model { get; private set; } = model;
    public string ByName { get; private set; } = byName;
    public DateTimeOffset At { get; private set; } = at;
    [Sensitive] public List<CheckResult> Results { get; private set; } = results;
}
