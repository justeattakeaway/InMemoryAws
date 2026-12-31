// Translated from behavioral/sts/check_get_caller_identity_is_stable_across_calls.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-is-stable-across-calls</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityIsStableAcrossCalls
{
    /// <summary>
    /// GetCallerIdentity is a pure read: repeated calls must return identical identity.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-is-stable-across-calls")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        var calls = new List<GetCallerIdentityResponse>();
        foreach (var _ in Enumerable.Range(0, 3))
        {
            calls.Add(await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        }

        var first = calls[0];

        foreach (var (i, later) in (calls.Skip(1).ToList().Select((x, i) => (i + 2, x))))
        {
            foreach (var field in new[] { "Account", "Arn", "UserId" })
            {
                Ensure(
                    Py.Equal(Member(first, field), Member(later, field)),
                    $"{field} changed between call 1 and call {i}: {Py.Str(Member(first, field))} vs {Py.Str(Member(later, field))}");
            }
        }
    }
}
