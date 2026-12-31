// Translated from behavioral/sts/check_assume_role_invalid_session_name_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-invalid-session-name-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleInvalidSessionNameCharsRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedRoleSessionName = "bad session name!";

    /// <summary>
    /// RoleSessionName containing characters outside the allowed pattern must be rejected.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-invalid-session-name-chars-rejected")]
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

        // Positive control: the same well-formed-but-nonexistent role ARN with a VALID RoleSessionName
        // reaches AccessDenied, not ValidationError. Without this, a target that rejects every
        // AssumeRole call from this client -- for any reason -- would score identically to one that
        // specifically validates RoleSessionName chars.
        var (controlCode, controlMessage) = await Refusal(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        }));
        Ensure(
            controlCode == "AccessDenied",
            $"positive control: expected AccessDenied for a valid RoleSessionName against a nonexistent role, got {controlCode}");
        Ensure(controlMessage == await DeniedMessage(roleArn), controlMessage);

        var (code, message) = await Refusal(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = RefusedRoleSessionName,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for invalid RoleSessionName characters, got {code}");
        Ensure(
            message == "1 validation error detected: Value 'bad session name!' at 'roleSessionName' failed to satisfy constraint: Member must satisfy regular expression pattern: [\\w+=,.@-]*",
            message);
    }
}
