// Translated from behavioral/iam/check_list_user_policies_max_items_one_marker_walk.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-user-policies-max-items-one-marker-walk</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUserPoliciesMaxItemsOneMarkerWalk
{
    private const string Check = "list-user-policies-max-items-one-marker-walk";

    private static readonly Regex UserArn = new Regex(@"^arn:aws[\w-]*:iam::\d{12}:user/.+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// ListUserPolicies at MaxItems=1 over a user with two inline policies pages one name at a time through
    /// Marker, ends on a page without one, and names each policy exactly once.
    /// </summary>
    [Test]
    [DisplayName("iam.list-user-policies-max-items-one-marker-walk")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-upolpg-");
        var created = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        Ensure(Py.MatchStart(UserArn, created.Arn).Success, $"CreateUser returned an Arn of unexpected shape: {Py.Repr(created.Arn)}");

        var wanted = new Dictionary<string, string> { ["deny-sqs-purge"] = "sqs:PurgeQueue", ["deny-sns-delete"] = "sns:DeleteTopic" };

        foreach (var (policy, action) in (wanted.Select(x => (x.Key, x.Value))))
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = policy, PolicyDocument = Doc(action) });
            ctx.OnCleanup(Teardown(
                () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = policy }),
                "NoSuchEntity"));
        }

        var deadline = FidelityTime.Monotonic() + WaitBudget(ctx);

        while (true)
        {
            var names = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []).ToHashSet();

            if (names.SetEquals(wanted.Keys.ToHashSet()))
            {
                break;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"an unpaged ListUserPolicies never showed {Py.Repr(wanted.Keys.Order(StringComparer.Ordinal).ToList())}; last {Py.Repr(names.Order(StringComparer.Ordinal).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var first = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user, MaxItems = 1 });
        Ensure((first.PolicyNames ?? []).Count == 1, $"a truncated MaxItems=1 page returned {Py.Repr((first.PolicyNames ?? []))}");
        Ensure(first.IsTruncated!.Value == true, $"first page over two policies was not truncated: {Py.Repr(first)}");
        Ensure(!string.IsNullOrEmpty(first.Marker), $"a truncated first page carried no Marker: {Py.Repr(first)}");

        var listed = (first.PolicyNames ?? []).ToList();
        var marker = first.Marker;
        var pages = 1;

        while (true)
        {
            var page = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user, MaxItems = 1, Marker = marker });
            pages += 1;
            var held = (page.PolicyNames ?? []).Count;

            if (page.IsTruncated == true)
            {
                Ensure(held == 1, $"truncated page {pages} held {Py.Repr((page.PolicyNames ?? []))} at MaxItems=1");
            }
            else
            {
                Ensure(held <= 1, $"last page {pages} held {Py.Repr((page.PolicyNames ?? []))} at MaxItems=1");
            }

            listed.AddRange((page.PolicyNames ?? []));

            if (page.IsTruncated != true)
            {
                Ensure(page.Marker is null, $"the last page still carried a Marker: {Py.Repr(page)}");
                break;
            }

            Ensure(!string.IsNullOrEmpty(page.Marker), $"truncated page {pages} carried no Marker: {Py.Repr(page)}");
            marker = page.Marker;
            Ensure(pages < 6, $"two policies at MaxItems=1 still truncated after {pages} pages: {Py.Repr(listed)}");
        }

        Ensure(listed.Count == listed.ToHashSet().Count, $"a policy name appeared on more than one page: {Py.Repr(listed)}");
        Ensure(
            listed.ToHashSet().SetEquals(wanted.Keys.ToHashSet()),
            $"the pages together named {Py.Repr(listed)}, expected {Py.Repr(wanted.Keys.Order(StringComparer.Ordinal).ToList())}");

        foreach (var (policy, action) in (wanted.Select(x => (x.Key, x.Value))))
        {
            JsonNode? stored = Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = policy })).PolicyDocument);
            stored = Py.IsString(stored) ? JsonNode.Parse(stored!.GetValue<string>()) : stored;
            JsonNode? got = stored!["Statement"]![0]!["Action"];
            Ensure(Py.Equal(got, action), $"policy {Py.Repr(policy)} read back Action {Py.Repr(got)}, expected {Py.Repr(action)}");
        }
    }

    private static string Doc(string action)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = action, ["Resource"] = "*" }),
        });
    }

    private static double WaitBudget(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? 60.0 : Math.Max(10.0, Math.Min(90.0, left!.Value - 30.0));
    }
}
