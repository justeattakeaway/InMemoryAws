// Translated from behavioral/sts/check_get_caller_identity_unsigned_request_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Xml;
using System.Xml.Linq;
using Amazon.SecurityToken.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-unsigned-request-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityUnsignedRequestRejected
{
    private const string MissingAuthMessage = "Request is missing Authentication Token";

    /// <summary>
    /// A GetCallerIdentity request carrying no SigV4 authentication at all is refused HTTP 403 with
    /// MissingAuthenticationToken, not served as an anonymous call.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-unsigned-request-rejected")]
    [KnownFidelityGap(FidelityGap.Other, "an unsigned request acts as the account's root user even under strict enforcement, as clients made without credentials send no signature")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;

        static XElement Parse(string body)
        {
            try
            {
                return XElement.Parse(body);
            }
            catch (XmlException exc)
            {
                throw Fail($"the refusal body is not XML ({exc.Message}): {Py.Repr(Py.Head(body, 200))}");
            }
        }

        static (string Arn, string Account, string UserId) Identity(GetCallerIdentityResponse response) =>
            (response.Arn, response.Account, response.UserId);

        // Positive control: the ordinary signed call succeeds first, on the same endpoint.
        var control = Identity(await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(!string.IsNullOrEmpty(control.Account), $"positive control failed: {Py.Repr(control)}");

        var (status, text) = await PostForm(ctx, AwsServiceType.Sts, "Action=GetCallerIdentity&Version=2011-06-15", signed: false);
        Ensure(
            status == 403,
            $"an entirely unsigned GetCallerIdentity request was not refused: expected HTTP 403, got {status} with body starting {Py.Repr(Py.Head(text, 200))}");
        var root = Parse(text);
        var code = FindText(root, "Code");
        Ensure(
            code == "MissingAuthenticationToken",
            $"wrong error code for an unsigned request: expected 'MissingAuthenticationToken', got {Py.Repr(code)} (body {Py.Repr(Py.Head(text, 200))})");
        var message = FindText(root, "Message");
        Ensure(
            message == MissingAuthMessage,
            $"wrong error message for an unsigned request: expected {Py.Repr(MissingAuthMessage)}, got {Py.Repr(message)}");

        // The refusal discloses no identity.
        Ensure(
            FindText(root, "Account") is null,
            $"the refusal of an unsigned request disclosed an Account field: {Py.Repr(Py.Head(text, 200))}");
        Ensure(!text.Contains(control.Account, StringComparison.Ordinal), "the account id appeared in the body of a 403 for an unsigned request");

        // The endpoint stays healthy for a properly signed call made right after the refusal.
        var restored = Identity(await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(
            restored == control,
            $"the signed call stopped matching after the unsigned one was refused: expected {Py.Repr(control)}, got {Py.Repr(restored)}");
    }
}
