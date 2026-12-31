// Translated from behavioral/iam/check_list_groups_granted_on_one_group_arn_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-groups-granted-on-one-group-arn-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListGroupsGrantedOnOneGroupArnDenied
{
    private const string Check = "list-groups-granted-on-one-group-arn-denied";

    private static readonly List<Tag> Tag = [new Tag { Key = "sim2real", Value = Check }];
    // A denial may end with a pointer to its per-request authorization id, which appears twice.
    private static readonly Regex Pointer = new Regex(@"\. Go to https://\S+#/authorization-details/(\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \1$", RegexOptions.CultureInvariant);

    /// <summary>
    /// ListGroups is authorized on the group path it lists, not on a group: an Allow on one group's ARN is
    /// denied naming group&lt;PathPrefix&gt;, while an Allow on "*" or that path lists it. Reference:
    /// https://docs.aws.amazon.com/service-authorization/latest/reference/list_awsidentityandaccessmanagementiam.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-groups-granted-on-one-group-arn-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var stem = FidelityContext.UniqueName("sim2real-lgscope-");
        var path = $"/sim2real/{stem}/";

        var group = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = $"{stem}-g", Path = path })).Group;
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group.GroupName }), "NoSuchEntity"));
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = $"{stem}-u", Tags = Tag })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user.UserName }), "NoSuchEntity"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user.UserName, PolicyName = "list", PolicyDocument = Grant("*") });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user.UserName, PolicyName = "list" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user.UserName })).AccessKey;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user.UserName, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        var caller = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        var listed = ("ok", Py.Repr(new List<string> { group.GroupName }), "");

        var got = await Settle(ctx, () => Outcome(caller, path), a => a == listed, "ListGroups under an Allow on '*' listing the group");
        Ensure(got == listed, $"under Resource '*' ListGroups answered {Py.Repr(got)}");

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user.UserName, PolicyName = "list", PolicyDocument = Grant(group.Arn) });
        got = await Settle(
            ctx,
            () => Outcome(caller, path),
            a => a.Item1 == "refused",
            "ListGroups being refused under an Allow on one group ARN");
        var want = Denial(got, user.Arn, $"arn:aws:iam::{ctx.Account}:group{path}");
        Ensure(got == want, $"under an Allow on the group's ARN ListGroups answered {Py.Repr(got)}");

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user.UserName,
            PolicyName = "list",
            PolicyDocument = Grant($"arn:aws:iam::{ctx.Account}:group{path}*"),
        });
        got = await Settle(
            ctx,
            () => Outcome(caller, path),
            a => a == listed,
            "ListGroups listing the group under an Allow on its path prefix");
        Ensure(got == listed, $"under an Allow on the path prefix ListGroups answered {Py.Repr(got)}");

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user.UserName, PolicyName = "list", PolicyDocument = Grant("*") });
        got = await Settle(ctx, () => Outcome(caller, path), a => a == listed, "ListGroups listing the group again under an Allow on '*'");
        Ensure(got == listed, $"after restoring Resource '*' ListGroups answered {Py.Repr(got)}");
    }

    private static string Grant(string resource)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:ListGroups", ["Resource"] = resource }),
        });
    }

    /// <summary>
    /// `("ok", group names, "")` or `("refused", code, message)` for ListGroups under `path`.
    /// </summary>
    private static async Task<(string, string, string)> Outcome(AmazonIdentityManagementServiceClient client, string path)
    {
        ListGroupsResponse page = default!;
        try
        {
            page = await client.ListGroupsAsync(new ListGroupsRequest { PathPrefix = path });
        }
        catch (AmazonServiceException exc)
        {
            return ("refused", exc.ErrorCode, exc.Message);
        }

        return ("ok", Py.Repr((page.Groups ?? []).Select(g => g.GroupName).Order(StringComparer.Ordinal).ToList()), "");
    }

    /// <summary>
    /// The AccessDenied `got` should be, naming `resource`; a well-formed pointer is kept.
    /// </summary>
    private static (string, string, string) Denial((string, string, string) got, string userArn, string resource)
    {
        var text = $"User: {userArn} is not authorized to perform: iam:ListGroups on resource: {resource} because no identity-based policy allows the iam:ListGroups action";
        var found = Py.Search(Pointer, got.Item3);
        return ("refused", "AccessDenied", text + (found.Success ? found.Value : ""));
    }

    /// <summary>
    /// Read until `done(answer)`: a policy change reaches enforcement a little after it returns.
    /// </summary>
    private static async Task<T> Settle<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        double? left = ctx.TimeLeftSeconds;
        left = left ?? 900.0;
        var deadline = FidelityTime.Monotonic() + Math.Max(5.0, left!.Value - 30.0);
        T answer = default!;

        foreach (var _ in Enumerable.Range(0, 25))
        {
            answer = await read();

            if (done(answer))
            {
                return answer;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        throw Fail($"{what} never happened; last answer {Py.Repr(answer)}");
    }
}
