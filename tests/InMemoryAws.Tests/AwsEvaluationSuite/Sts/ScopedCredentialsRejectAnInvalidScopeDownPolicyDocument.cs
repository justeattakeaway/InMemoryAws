// Translated from behavioral/sts/check_scoped_credentials_reject_an_invalid_scope_down_policy_document.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-reject-an-invalid-scope-down-policy-document</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsRejectAnInvalidScopeDownPolicyDocument
{
    private const string Check = "scoped-credentials-reject-an-invalid-scope-down-policy-document";

    private static readonly Regex AccessKey = new Regex(@"^ASIA[A-Z0-9]{16}$", RegexOptions.CultureInvariant);
    private static readonly Regex RoleId = new Regex(@"^AROA[A-Z0-9]{16,}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// GetScopedCredentials refuses a scope-down policy with a Principal, without statements or with an
    /// unknown Effect as MalformedPolicyDocument (400) naming the defect, and issues the valid one.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-reject-an-invalid-scope-down-policy-document")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scope-doc-");

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var made = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;

        async Task DropRole(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DropRole());
        Ensure(Py.MatchStart(RoleId, made.RoleId).Success, $"RoleId has the shape {made.RoleId.Length} chars");

        JsonNode? allow = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "narrow-own-session", PolicyDocument = Dumps(allow) });

        async Task DropInline(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "narrow-own-session" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DropInline());

        var sessionName = FidelityContext.UniqueName("sim2real-doc-");
        var session = await WhileDenied(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = made.Arn, RoleSessionName = sessionName }));
        var assumedArn = session.AssumedRoleUser.Arn;
        var expectedArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{sessionName}";
        Ensure(assumedArn == expectedArn, $"AssumeRole returned an ARN of {assumedArn.Length} chars");
        var caller = StsAs(ctx, session.Credentials);

        JsonNode? statement = new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" };

        // The legal neighbour: the same statement as a valid document is issued, keeping the identity.
        var valid = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)statement?.DeepClone()) });
        var issued = await WhileDenied(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = valid }));
        var keyId = issued.Credentials.AccessKeyId;
        Ensure(Py.MatchStart(AccessKey, keyId).Success, $"scoped AccessKeyId has {keyId.Length} chars");
        Ensure(issued.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(issued.ScopedPoliciesCount)}");
        var seen = (await StsAs(ctx, issued.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(seen == assumedArn, "the scoped credentials resolve to another identity than the session");

        List<(JsonNode?, string)> cases = 
        [
            (new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray((JsonNode?)JsonMerge(statement, new JsonObject { ["Principal"] = "*" })),
            }, "Has prohibited field Principal"),
            (new JsonObject { ["Version"] = "2012-10-17" }, "Policy has no statements"),
            (new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray((JsonNode?)JsonMerge(statement, new JsonObject { ["Effect"] = "Sometimes" })),
            }, "Invalid effect: Sometimes"),
        ];

        foreach (var (document, message) in cases)
        {
            var got = await Refused(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Dumps(document) }));
            Ensure(got == ("MalformedPolicyDocument", message, 400), $"scope-down policy {Py.Repr(Dumps(document))} gave {Py.Repr(got)}");
        }

        // Each refusal left the session able to scope down again with the valid document.
        var again = await caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = valid });
        Ensure(again.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(again.ScopedPoliciesCount)}");
        Ensure(again.Credentials.AccessKeyId != keyId, "a second issue returned the same access key");
    }

    /// <summary>
    /// Code, message and HTTP status of the ClientError `call` raises; a success fails the check.
    /// </summary>
    private static async Task<(string, string, int)> Refused<T>(Func<Task<T>> call)
    {
        T answer = default!;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message, (int)exc.StatusCode);
        }

        throw Fail($"the request was accepted instead of refused: {Py.Repr(answer)}");
    }

    /// <summary>
    /// Run `call`, repeating it while IAM still answers AccessDenied for a fresh grant.
    /// </summary>
    private static async Task<T> WhileDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 300.0;
                var last = attempt == attempts - 1 || left < pause + 45;

                if (exc.ErrorCode != "AccessDenied" || last)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    private static AmazonSecurityTokenServiceClient StsAs(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }
}
