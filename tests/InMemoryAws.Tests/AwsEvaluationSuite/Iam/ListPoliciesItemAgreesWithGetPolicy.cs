// Translated from behavioral/iam/check_list_policies_item_agrees_with_get_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-policies-item-agrees-with-get-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListPoliciesItemAgreesWithGetPolicy
{
    private const string Check = "list-policies-item-agrees-with-get-policy";

    private static readonly (string, string, string, string, string, string, string, string, string, string) Shared = ("Arn", "AttachmentCount", "CreateDate", "DefaultVersionId", "IsAttachable", "Path", "PermissionsBoundaryUsageCount", "PolicyId", "PolicyName", "UpdateDate");

    /// <summary>
    /// A customer managed policy's ListPolicies item carries the same values GetPolicy reports for every
    /// member both return, including the attachment and boundary counts and the default version, while only
    /// GetPolicy returns its description and tags.
    /// </summary>
    [Test]
    [DisplayName("iam.list-policies-item-agrees-with-get-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-lpview-");
        var path = $"/{baseValue}/";
        var description = $"view parity for {baseValue}";
        var tagSet = new Dictionary<string, string> { ["team"] = "parity", ["stage"] = "check" };

        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = baseValue,
            Path = path,
            PolicyDocument = Doc("sqs:GetQueueUrl"),
            Description = description,
            Tags = (tagSet.Select(x => (x.Key, x.Value))).Select(pair => new Tag { Key = pair.Item1, Value = pair.Item2 }).ToList(),
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));

        await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = Doc("sqs:ListQueues"),
            SetAsDefault = true,
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = "v1" }),
            "NoSuchEntity"));

        var group = $"{baseValue}-g";
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = path });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = arn });
        ctx.OnCleanup(Teardown(
            () => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = arn }),
            "NoSuchEntity"));

        var user = $"{baseValue}-u";
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = path, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = user, PermissionsBoundary = arn });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = user }),
            "NoSuchEntity"));

        var (got, item) = await Settled(iam, path, arn);

        Ensure(
            got.DefaultVersionId == "v2",
            $"GetPolicy DefaultVersionId is {Py.Repr(got.DefaultVersionId)}, expected 'v2' after the second version was set as default");
        Ensure(got.Description == description, $"GetPolicy Description is {Py.Repr(got.Description)}");
        Ensure(got.Path == path, $"GetPolicy Path is {Py.Repr(got.Path)}, expected {Py.Repr(path)}");
        Ensure(got.IsAttachable!.Value == true, $"GetPolicy IsAttachable is {Py.Repr(got.IsAttachable)}");
        Dictionary<string, string> gotTags = (got.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(gotTags, tagSet), $"GetPolicy Tags are {Py.Repr(gotTags)}, expected {Py.Repr(tagSet)}");

        var differing = new[]
        {
            Shared.Item1,
            Shared.Item2,
            Shared.Item3,
            Shared.Item4,
            Shared.Item5,
            Shared.Item6,
            Shared.Item7,
            Shared.Item8,
            Shared.Item9,
            Shared.Item10,
        }.Where(m => !Py.Equal(
            Member(item, m),
            Member(got, m))).ToDictionary(m => m, m => (Member(item, m), Member(got, m)));
        Ensure(differing.Count == 0, $"ListPolicies item and GetPolicy disagree (list, get): {Py.Repr(differing)}");
        // A listing returns a subset of a policy's attributes: neither its tags nor its description.
        foreach (var member in new[] { "Tags", "Description" })
        {
            Ensure(Member(item, member) is null, $"ListPolicies item carries {member} {Py.Repr(Member(item, member))}");
        }

        foreach (var usage in new[] { "PermissionsPolicy", "PermissionsBoundary" })
        {
            var hits = await Listed(iam, path, arn, new ListPoliciesRequest { OnlyAttached = true, PolicyUsageFilter = usage });
            Ensure(
                hits.Count == 1,
                $"ListPolicies OnlyAttached with PolicyUsageFilter={usage} returned {hits.Count} item(s) for a policy attached to a group and used as a user's boundary, expected 1");
        }
    }

    private static string Doc(string action)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = "*" }),
        });
    }

    /// <summary>
    /// Every ListPolicies item under `path` whose Arn is `arn`, across all pages.
    /// </summary>
    private static async Task<List<ManagedPolicy>> Listed(AmazonIdentityManagementServiceClient iam, string path, string arn, ListPoliciesRequest filters)
    {
        List<ManagedPolicy> found = [];

        await foreach (var page in iam.Paginators.ListPolicies(With(filters, r =>
        {
            r.Scope = PolicyScopeType.Local;
            r.PathPrefix = path;
        })).Responses)
        {
            found.AddRange((page.Policies ?? []).Where(p => p.Arn == arn));
        }

        return found;
    }

    /// <summary>
    /// GetPolicy and the ListPolicies item once both report one attachment and one boundary use.
    /// </summary>
    private static async Task<(ManagedPolicy, ManagedPolicy)> Settled(AmazonIdentityManagementServiceClient iam, string path, string arn, double budgetS = 90.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var got = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
            var items = await Listed(iam, path, arn, new ListPoliciesRequest());
            var ready = got.AttachmentCount == 1 && got.PermissionsBoundaryUsageCount == 1 && items.Count == 1 && items[0].AttachmentCount == 1 && items[0].PermissionsBoundaryUsageCount == 1;

            if (ready)
            {
                return (got, items[0]);
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"after {budgetS}s GetPolicy counts were {Py.Repr(got.AttachmentCount)}/{Py.Repr(got.PermissionsBoundaryUsageCount)} and ListPolicies held {items.Count} matching item(s): {Py.Repr(items)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
