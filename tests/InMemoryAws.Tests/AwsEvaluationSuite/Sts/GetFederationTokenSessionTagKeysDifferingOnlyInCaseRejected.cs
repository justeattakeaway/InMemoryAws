// Translated from behavioral/sts/check_get_federation_token_session_tag_keys_differing_only_in_case_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-session-tag-keys-differing-only-in-case-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenSessionTagKeysDifferingOnlyInCaseRejected
{
    private static readonly List<IamTag> Label = [new IamTag { Key = "sim2real", Value = "federation-tag-key-case" }];
    private const string CaseClash = "Duplicate tag keys found. Please note that Tag keys are case insensitive.";
    // Fresh keys, and a user policy just written, answer these until they reach STS.
    private static readonly (string, string) Settling = ("InvalidClientTokenId", "AccessDenied");

    /// <summary>
    /// GetFederationToken refuses session tags Department and department together, as tag keys are case
    /// insensitive, while distinct keys mint a federated session that resolves to its name. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetFederationToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-session-tag-keys-differing-only-in-case-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var user = FidelityContext.UniqueName("sim2real-fedcase-");
        var made = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = Label })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var userArn = made.Arn;
        Ensure(
            Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:user/{Regex.Escape(user)}", userArn).Success,
            $"CreateUser returned an ARN of unexpected shape: {Py.Repr(userArn)}");
        var partition = userArn.Split(":").ToList()[1];

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = "federate-with-tags",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:GetFederationToken", "sts:TagSession"),
                    ["Resource"] = "*",
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = "federate-with-tags" }),
            "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        var asUser = ctx.StsClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        // Positive control: two keys that differ in more than case.
        var fed = await AfterSettling(() => asUser.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = "tagged-ok",
            Tags = [new StsTag { Key = "Department", Value = "Marketing" }, new StsTag { Key = "Division", Value = "Retail" }],
        }));
        var fedArn = fed.FederatedUser.Arn;
        var expectedFed = $"arn:{partition}:sts::{ctx.Account}:federated-user/tagged-ok";
        Ensure(fedArn == expectedFed, $"the federated user ARN is {Py.Repr(fedArn)}, not {Py.Repr(expectedFed)}");
        var creds = fed.Credentials;
        var asFed = ctx.StsClient(credentials: creds);
        string who = (await AfterSettling(() => asFed.GetCallerIdentityAsync(new GetCallerIdentityRequest()))).Arn;
        Ensure(who == expectedFed, $"the federated credentials resolve to {Py.Repr(who)}, not to the federated user minted");

        // The one break: the second key repeats the first in other letter case.
        var got = await SettledRefusal(() => asUser.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = "tagged-clash",
            Tags = [new StsTag { Key = "Department", Value = "Marketing" }, new StsTag { Key = "department", Value = "Engineering" }],
        }));
        Ensure(got == ("InvalidParameterValue", CaseClash), $"session tags Department and department together gave {Py.Repr(got)}");

        // Either spelling on its own is the legal neighbour, accepted after the refusal.
        var lone = await AfterSettling(() => asUser.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = "tagged-lower",
            Tags = [new StsTag { Key = "department", Value = "Engineering" }],
        }));
        var loneArn = lone.FederatedUser.Arn;
        Ensure(
            loneArn == $"arn:{partition}:sts::{ctx.Account}:federated-user/tagged-lower",
            $"the single lower-case tag federated user has ARN suffix {Py.Repr(Py.RSplit(loneArn, ":", 1)[^1])}");
    }

    /// <summary>
    /// `call()`, retried with backoff (10 tries) while the user's key or grant settles.
    /// </summary>
    private static async Task<T> AfterSettling<T>(Func<Task<T>> call)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (!new[] { Settling.Item1, Settling.Item2 }.Contains(exc.ErrorCode) || attempt == 9)
                {
                    throw;
                }
            }

            // IAM exposes no readiness signal for a key or an inline policy.
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }

        throw Fail("the federating user never settled");
    }

    /// <summary>
    /// (code, message) `call()` is refused with; an accepted call fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"GetFederationToken accepted the request and returned {Py.Repr(answer)}");

    /// <summary>
    /// `_refused(call)`, asked again with backoff (10 tries) while the refusal is settling.
    /// </summary>
    private static async Task<(string, string)> SettledRefusal<T>(Func<Task<T>> call)
    {
        var pause = 1.0;
        var got = await Refused(call);

        foreach (var _ in Enumerable.Range(0, 9))
        {
            if (!new[] { Settling.Item1, Settling.Item2 }.Contains(got.Item1))
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
            got = await Refused(call);
        }

        return got;
    }
}
