using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Records;

internal sealed class LetterChecks : ISetupSteps
{
    public Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SetupStep>>([new(81, "letters", null, "/documents-admin?tab=templates")]);
}
