// Translated from behavioral/sts/check_assume_role_arn_pattern_validation_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-arn-pattern-validation-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleArnPatternValidationRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedRoleArn = "not-an-arn";

    /// <summary>
    /// A RoleArn that doesn't match the ARN pattern must be rejected with ValidationError (distinct from
    /// AccessDenied for a well-formed-but-nonexistent/untrusted ARN).
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-arn-pattern-validation-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // (code, message) of the error `fn` raises; AssertionError when it succeeds.
        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

        async Task<string> NonexistentRoleArn()
        {
            // Well-formed ARN that refers to no real role: passes ARN pattern validation but
            // can never authorize — the positive control for "reaches authorization", distinct
            // from a malformed ARN that must be rejected before authorization is even attempted.
            var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
            return $"arn:aws:iam::{accountId}:role/{FidelityContext.UniqueName("sim2real-behav-no-such-role-")}";
        }

        async Task<string> DeniedMessage(string roleArn)
        {
            // STS names the calling identity and the role it refused to hand out.
            var callerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
            return $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {Py.Str(roleArn)}";
        }

        var client = ctx.StsClient(maxAttempts: 1);

        var controlArn = await NonexistentRoleArn();
        var (controlCode, controlMessage) = await Refusal(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = controlArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        }));
        Ensure(
            controlCode == "AccessDenied",
            $"positive control: a well-formed but nonexistent RoleArn must clear pattern validation and reach authorization as AccessDenied, got {controlCode}");
        Ensure(controlMessage == await DeniedMessage(controlArn), controlMessage);

        var (code, message) = await Refusal(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = RefusedRoleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for malformed RoleArn, got {code}");
        Ensure(
            message == "1 validation error detected: Value 'not-an-arn' at 'roleArn' failed to satisfy constraint: Member must have length greater than or equal to 20",
            message);
    }
}
