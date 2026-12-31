// Translated from behavioral/iam/check_not_principal_in_a_role_trust_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.not-principal-in-a-role-trust-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotPrincipalInARoleTrustPolicy
{
    private const string Check = "not-principal-in-a-role-trust-policy";

    private const int PaceS = 2;

    // CreateRole's answer for each trust policy: "OK" or (code, message).
    private static readonly JsonNode? ExpectedCreate = new JsonObject
    {
        ["allow-not-principal"] = ToJson(("MalformedPolicyDocument", "Allow with NotPrincipal is not allowed.")),
        ["deny-not-principal"] = ToJson(("MalformedPolicyDocument", "AssumeRole policy must not contain NotPrincipal field.")),
    };

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// CreateRole refuses a trust policy with NotPrincipal as MalformedPolicyDocument, worded one way with
    /// Allow and another with Deny, so no role trusts by NotPrincipal, while the role it names is created
    /// with a plain trust. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_notprincipal.html
    /// </summary>
    [Test]
    [DisplayName("iam.not-principal-in-a-role-trust-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var iam = ctx.Iam;
        var root = $"arn:aws:iam::{account}:root";
        // The role the NotPrincipal names, created with a plain trust: CreateRole itself works.
        var namedArn = await CreateRole(
            ctx,
            iam,
            FidelityContext.UniqueName("sim2real-behav-trustnp-named-"),
            Trust(new JsonObject { ["Effect"] = "Allow", ["Principal"] = new JsonObject { ["AWS"] = root } }));
        JsonNode? trusts = new JsonObject
        {
            ["allow-not-principal"] = Trust(new JsonObject { ["Effect"] = "Allow", ["NotPrincipal"] = new JsonObject { ["AWS"] = namedArn } }),
            ["deny-not-principal"] = Trust(
                new JsonObject { ["Effect"] = "Allow", ["Principal"] = new JsonObject { ["AWS"] = root } },
                new JsonObject { ["Effect"] = "Deny", ["NotPrincipal"] = new JsonObject { ["AWS"] = namedArn } }),
        };
        JsonNode? observed = new JsonObject();

        foreach (var (label, doc) in (trusts!.AsObject().Select(x => (x.Key, x.Value))))
        {
            var name = FidelityContext.UniqueName($"sim2real-behav-trustnp-{Py.Head(label, 5)}-");

            try
            {
                await CreateRole(ctx, iam, name, doc?.DeepClone());
                observed![label] = "OK";
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                observed![label] = ToJson((err.ErrorCode, Plain(err.Message)));
            }
        }

        Ensure(
            Py.Equal(observed, ExpectedCreate),
            $"trust policies with NotPrincipal: expected {Py.Repr(ExpectedCreate)}, observed {Py.Repr(observed)}");
    }

    /// <summary>
    /// A denial message without the per-request authorization-details suffix.
    /// </summary>
    private static string Plain(string message)
    {
        return !string.IsNullOrEmpty(message) ? Details.Replace(message, "") : message;
    }

    private static JsonNode? Trust(params JsonNode?[] statements)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = ToJson(statements.Select(s => JsonMerge(s, new JsonObject { ["Action"] = "sts:AssumeRole" })).ToList()),
        };
    }

    /// <summary>
    /// A mutating call, spaced from the previous one.
    /// </summary>
    private static async Task<T> Paced<T>(Func<Task<T>> call)
    {
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        return await call();
    }

    private static async Task<string> CreateRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, JsonNode? trust)
    {
        string arn = (await Paced(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        }))).Role.Arn;
        ctx.OnCleanup(Teardown(() => Paced(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name })), "NoSuchEntity"));
        return arn;
    }
}
