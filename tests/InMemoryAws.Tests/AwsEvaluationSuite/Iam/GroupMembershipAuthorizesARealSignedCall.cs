// Translated from behavioral/iam/check_group_membership_authorizes_a_real_signed_call.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.group-membership-authorizes-a-real-signed-call</summary>
[Category("AwsEvaluationSuite")]
public sealed class GroupMembershipAuthorizesARealSignedCall
{
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };
    private const string GroupPolicy = "sim2real-behav-grp-getuser";

    // The AccessDenied message ends in a per-call authorization id (also embedded in the console
    // URL), so the full string is never repeatable: the message varies per call in that one token,
    // and a full match pins every other character.
    private const string AuthzTail = "\\. Go to https://\\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: [A-Za-z0-9]+";

    /// <summary>
    /// A grant held only by a group authorizes a member's real signed call: the user is refused with
    /// AccessDenied and the exact no-policy message before joining, allowed while a member, and refused the
    /// same way again after removal.
    /// </summary>
    [Test]
    [DisplayName("iam.group-membership-authorizes-a-real-signed-call")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-grp-user-");
        var group = FidelityContext.UniqueName("sim2real-behav-grp-");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var userArn = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.Arn;

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = GroupPolicy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = userArn }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = GroupPolicy }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        var asUser = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        // --- Pre-state: NOT a member yet, and holding no identity policy, so nothing can authorize
        // this call. Poll past credential replication only -- AccessDenied here is the answer.
        var before = await Poll(
            () => Outcome(() => asUser.GetUserAsync(new GetUserRequest { UserName = user })),
            o => !Propagation.Contains(o.Item1),
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the freshly minted access key stops being rejected as unreplicated");
        var noAllow = $"User: {userArn} is not authorized to perform: iam:GetUser on resource: user {user} because no identity-based policy allows the iam:GetUser action";
        var (beforeCode, beforeMessage) = before;
        Ensure(
            beforeCode == "AccessDenied" && beforeMessage == ExpectedDenial(beforeMessage!, noAllow),
            $"a user with no identity policy and no group must be refused with exactly AccessDenied for lack of an allow before joining; got {Py.Repr(before)} -- anything else means something else authorized it");

        // --- Break exactly one thing, in the permitting direction: join the group.
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = group, UserName = user });
        ctx.OnCleanup(() => LeaveGroup(iam, group, user));
        var joined = await Members(iam, group);
        Ensure(joined.Contains(user), $"membership must be observable before anything is inferred from it: {Py.Repr(user)} not in {Py.Repr(joined)}");

        var during = await Poll(
            () => Outcome(() => asUser.GetUserAsync(new GetUserRequest { UserName = user })),
            o => o.Item1 == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the group's inherited permission takes effect on the real signed GetUser");
        Ensure(
            during.Item1 == "UNEXPECTED_SUCCESS",
            $"the group policy is the ONLY grant in play, so the real signed GetUser must succeed while the user is a member; got {Py.Repr(during)} -- group inheritance is not enforced");

        // --- Reverse it: removal must revoke, so the success was caused by membership alone.
        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = group, UserName = user });
        var after = await Poll(
            () => Outcome(() => asUser.GetUserAsync(new GetUserRequest { UserName = user })),
            o => o.Item1 == "AccessDenied",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "leaving the group revokes the inherited permission");
        var (afterCode, afterMessage) = after;
        Ensure(
            afterCode == "AccessDenied" && afterMessage == ExpectedDenial(afterMessage!, noAllow),
            $"removing the only grant must refuse the real signed call with exactly AccessDenied, for lack of an allow, again; got {Py.Repr(after)} -- the permission outlived the membership");
        var left = await Members(iam, group);
        Ensure(
            !left.Contains(user),
            $"the two views must agree at both ends: {Py.Repr(user)} is still in the paginated membership {Py.Repr(left)} after remove_user_from_group");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// (code, message) of the captured AWS error, or a sentinel pair that cannot be mistaken for one on
    /// success.
    /// </summary>
    private static async Task<(string, string?)> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message);
        }

        return ("UNEXPECTED_SUCCESS", null);
    }

    private static async Task<T> Poll<T, T2>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{Py.Str(description)} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// Every member of the group, paginated -- a shared account can push a user off page one.
    /// </summary>
    private static async Task<List<string>> Members(AmazonIdentityManagementServiceClient iam, string group)
    {
        List<string> names = [];
        var paginator = iam;

        await foreach (var page in paginator.Paginators.GetGroup(new GetGroupRequest { GroupName = group }).Responses)
        {
            names.AddRange((page.Users ?? []).Select(u => u.UserName));
        }

        return names;
    }

    /// <summary>
    /// Teardown-only: the body removes the membership itself, so tolerate it already being gone.
    /// </summary>
    private static async Task LeaveGroup(AmazonIdentityManagementServiceClient iam, string group, string user)
    {
        try
        {
            await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = group, UserName = user });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// `head` followed by the authorization-details pointer that ends `message`: the pointer's region and
    /// per-request authorization id are the only parts read back from it.
    /// </summary>
    private static string ExpectedDenial(string message, string head)
    {
        var found = Py.Search(AuthzTail + @"\Z", message ?? "");
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }
}
