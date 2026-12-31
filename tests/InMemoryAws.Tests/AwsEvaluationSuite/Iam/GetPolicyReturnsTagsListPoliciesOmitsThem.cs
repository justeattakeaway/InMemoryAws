// Translated from behavioral/iam/check_get_policy_returns_tags_list_policies_omits_them.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-policy-returns-tags-list-policies-omits-them</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPolicyReturnsTagsListPoliciesOmitsThem
{
    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// GetPolicy returns a customer-managed policy's Tags and Description as created, while
    /// ListPolicies(Scope=Local) lists the same policy without either key.
    /// </summary>
    [Test]
    [DisplayName("iam.get-policy-returns-tags-list-policies-omits-them")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var suffix = FidelityContext.UniqueName("sim2real-behav-getpol");
        var path = $"/{suffix}/";
        var policyName = $"{suffix}-policy";
        var tagValue = FidelityContext.UniqueName("env-");
        var description = $"sim2real description {suffix}";

        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = PolicyDoc,
            Path = path,
            Description = description,
            Tags = [new Tag { Key = "Environment", Value = tagValue }],
        })).Policy;
        var arn = created.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));

        var got = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        Dictionary<string, string> gotTags = (got.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            gotTags.GetValueOrDefault("Environment") == tagValue,
            $"expected GetPolicy to echo tag Environment={Py.Repr(tagValue)}, got Tags={Py.Repr((got.Tags ?? []))}");
        Ensure(got.Description == description, $"expected GetPolicy Description {Py.Repr(description)}, got {Py.Repr(got.Description)}");

        var listed = await ListAll(iam, path);
        Ensure(listed.Count == 1, $"expected exactly 1 policy under {Py.Repr(path)}, got {Py.Repr(listed)}");
        var summary = listed[0];
        Ensure(summary.Arn == arn, $"listed Arn {Py.Repr(summary.Arn)} != created Arn {Py.Repr(arn)}");
        Ensure(
            summary.Tags is null || (summary.Tags ?? []).Count == 0,
            $"expected ListPolicies to omit Tags for a tagged policy, got {Py.Repr((summary.Tags ?? []))}");
        Ensure(
            summary.Description is null || string.IsNullOrEmpty(summary.Description),
            $"expected ListPolicies to omit Description for a described policy, got {Py.Repr(summary.Description)}");
    }

    private static async Task<List<ManagedPolicy>> ListAll(AmazonIdentityManagementServiceClient iam, string pathPrefix)
    {
        List<ManagedPolicy> outValue = [];

        await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local", PathPrefix = pathPrefix }).Responses)
        {
            outValue.AddRange((page.Policies ?? []));
        }

        return outValue;
    }
}
