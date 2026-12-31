// Translated from behavioral/sts/check_get_federation_token_invalid_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-invalid-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenInvalidNameRejected
{
    /// <summary>
    /// A federated user Name outside the allowed character pattern must be rejected.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-invalid-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a rejection, but the call succeeded with {Py.Repr(result)}");

        // Client-side parameter validation is off so the SERVICE's own input validation error
        // surfaces instead of a local ParamValidationError.
        var client = ctx.StsClient(maxAttempts: 1);

        // Positive control: the same call shape with a valid Name succeeds, on an account that
        // can otherwise call GetFederationToken -- so the rejection below is attributable to the
        // invalid Name, not to the account/credentials being unable to call it at all.
        var control = await client.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            DurationSeconds = 900,
        });
        Ensure(!string.IsNullOrEmpty(control.Credentials.SessionToken), Py.Repr(control));

        var badName = "bad name with spaces!";
        var (code, message) = await Error(() => client.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = badName,
            DurationSeconds = 900,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for an invalid federated user Name, got {code}");
        Ensure(
            message == $"1 validation error detected: Value '{badName}' at 'name' failed to satisfy constraint: Member must satisfy regular expression pattern: [\\w+=,.@-]*",
            message);
    }
}
