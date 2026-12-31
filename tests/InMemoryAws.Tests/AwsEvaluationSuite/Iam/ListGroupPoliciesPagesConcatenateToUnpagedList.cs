// Translated from behavioral/iam/check_list_group_policies_pages_concatenate_to_unpaged_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-group-policies-pages-concatenate-to-unpaged-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListGroupPoliciesPagesConcatenateToUnpagedList
{
    private static readonly (string, string, string, string, string) Actions = ("sns:ListTopics", "sqs:ListQueues", "s3:ListAllMyBuckets", "kms:ListKeys", "logs:DescribeLogGroups");

    /// <summary>
    /// ListGroupPolicies walked two names at a time by Marker returns pages that together equal the unpaged
    /// listing, in its order, with no name twice and every page but the last truncated.
    /// </summary>
    [Test]
    [DisplayName("iam.list-group-policies-pages-concatenate-to-unpaged-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-gpchain-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        var written = new HashSet<string>();

        foreach (var (i, action) in (new[] { Actions.Item1, Actions.Item2, Actions.Item3, Actions.Item4, Actions.Item5 }.Select((x, i) => (i, x))))
        {
            var name = $"inline-{i}-{action.Split(":").ToList()[0]}";
            await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
            {
                GroupName = group,
                PolicyName = name,
                PolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = "*" }),
                }),
            });
            ctx.OnCleanup(Teardown(
                () => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = name }),
                "NoSuchEntity"));
            written.Add(name);
        }

        var whole = await Unpaged(iam, group, written);

        List<List<string>> pages = [];
        string? marker = null;

        var completed = true;
        foreach (var _ in Enumerable.Range(0, 5 + 1))
        {
            var kw = !string.IsNullOrEmpty(marker) ? new ListGroupPoliciesRequest { Marker = marker } : new ListGroupPoliciesRequest();

            var resp = await iam.ListGroupPoliciesAsync(
                With(kw, r =>
                {
                    r.GroupName = group;
                    r.MaxItems = 2;
                }));
            var page = (resp.PolicyNames ?? []);
            Ensure(page.Count <= 2, $"a MaxItems=2 page held {page.Count} names: {Py.Repr(page)}");
            pages.Add(page);

            if (resp.IsTruncated != true)
            {
                Ensure(resp.Marker is null, $"the last page still carries a Marker: {Py.Repr(resp.Marker)}");
                completed = false;
                break;
            }

            marker = resp.Marker;
            Ensure(!string.IsNullOrEmpty(marker), $"page {pages.Count} is truncated but carries no Marker: {Py.Repr(resp)}");
        }

        if (completed)
        {
            throw Fail($"the Marker chain did not end within {5 + 1} pages: {Py.Repr(pages)}");
        }

        var joined = pages.SelectMany(page => page).ToList();
        Ensure(joined.Count == joined.ToHashSet().Count, $"a name appears on two pages: {Py.Repr(pages)}");
        Ensure(joined.SequenceEqual(whole), $"pages {Py.Repr(pages)} do not concatenate to the unpaged list {Py.Repr(whole)}");
        Ensure(pages.Count >= 3, $"five names at two per page arrived in {pages.Count} page(s): {Py.Repr(pages)}");
    }

    /// <summary>
    /// The one-call listing, once it holds every inline policy the check wrote.
    /// </summary>
    private static async Task<List<string>> Unpaged(AmazonIdentityManagementServiceClient iam, string group, HashSet<string> want, double budgetS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var resp = await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group });
            var names = (resp.PolicyNames ?? []);

            if (names.ToHashSet().SetEquals(want))
            {
                Ensure(resp.IsTruncated == false, $"an unpaged listing of {names.Count} names reports IsTruncated {Py.Repr(resp.IsTruncated)}");
                return names;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"after {budgetS}s the listing held {Py.Repr(names.Order(StringComparer.Ordinal).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
