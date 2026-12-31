// Translated from behavioral/sts/check_assume_role_source_identity_invalid_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-source-identity-invalid-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSourceIdentityInvalidCharactersRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedSourceIdentity = "sim2real bad identity";

    /// <summary>
    /// AssumeRole refuses a SourceIdentity holding a space, which the sourceIdentityType pattern forbids,
    /// with a ValidationError ahead of authorization against a target role.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-source-identity-invalid-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Client-side parameter validation off, so STS's own input validation answers instead of a
        // local ParamValidationError.
        var sts = ctx.StsClient(maxAttempts: 1);

        // A well-formed ARN naming no real role: it passes ARN shape validation but can never
        // authorize, so a well-formed SourceIdentity on the same call is refused for lack of
        // authorization rather than for a malformed request.
        var roleArn = $"arn:aws:iam::{ctx.Account}:role/{FidelityContext.UniqueName("sim2real-behav-no-such-role-")}";
        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");

        // Positive control: the identical call with a pattern-legal SourceIdentity reaches
        // authorization and is refused only for naming a role that does not exist, isolating the
        // disallowed character below as the one thing that changes the outcome.
        var (controlCode, controlMessage) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = sessionName,
            SourceIdentity = "sim2real-valid-identity",
        }));
        Ensure(controlCode == "AccessDenied", $"expected AccessDenied for the legal-SourceIdentity control call, got {controlCode}");
        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(controlMessage == $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}", controlMessage);

        var (code, message) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = sessionName,
            SourceIdentity = RefusedSourceIdentity,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for a SourceIdentity containing a space, got {code}");
        Ensure(
            message == "1 validation error detected: Value 'sim2real bad identity' at 'sourceIdentity' failed to satisfy constraint: Member must satisfy regular expression pattern: [\\w+=,.@-]*",
            message);
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; raises AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
}
