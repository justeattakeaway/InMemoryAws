// Translated from behavioral/sts/check_assume_role_duration_exceeds_max_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-duration-exceeds-max-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleDurationExceedsMaxRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 999_999;

    /// <summary>
    /// DurationSeconds beyond the absolute service maximum (43200s) must be rejected.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-duration-exceeds-max-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // (code, message) of the error `fn` raises; AssertionError when it succeeds.
        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

        async Task<string?> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        async Task<string> NonexistentRoleArn(string? accountId = null)
        {
            // Well-formed ARN that refers to no real role: passes ARN pattern validation but
            // can never authorize, the right substitute for negative AssumeRole assertions.
            var acct = accountId ?? await AccountId();
            return $"arn:aws:iam::{acct}:role/{FidelityContext.UniqueName("sim2real-behav-no-such-role-")}";
        }

        async Task<string> DeniedMessage(string roleArn)
        {
            // STS names the calling identity and the role it refused to hand out.
            var callerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
            return $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {Py.Str(roleArn)}";
        }

        var client = ctx.StsClient(maxAttempts: 1);
        var roleArn = await NonexistentRoleArn();

        // Positive control: the SAME nonexistent-role call, with an in-bounds duration, must be
        // refused for lack of authorization (AccessDenied) rather than for a malformed request.
        // This isolates DurationSeconds as the one thing that flips the outcome below, ruling out
        // "rejects every AssumeRole to this role" as an alternative explanation.
        var (controlCode, controlMessage) = await Refusal(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
            DurationSeconds = 3600,
        }));
        Ensure(controlCode == "AccessDenied", $"expected AccessDenied for the in-bounds-duration control call, got {controlCode}");
        Ensure(controlMessage == await DeniedMessage(roleArn), controlMessage);

        var (code, message) = await Refusal(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
            DurationSeconds = RefusedDurationSeconds,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for DurationSeconds beyond the max, got {code}");
        Ensure(
            message == "1 validation error detected: Value '999999' at 'durationSeconds' failed to satisfy constraint: Member must have value less than or equal to 43200",
            message);
    }
}
