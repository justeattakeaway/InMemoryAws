// Translated from behavioral/iam/check_attach_same_managed_policy_twice_is_idempotent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attach-same-managed-policy-twice-is-idempotent</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachSameManagedPolicyTwiceIsIdempotent
{
    private static readonly string Trust = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });
    private static readonly string Policy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// Attaching one managed policy twice to a role, a user and a group lists it once per entity with
    /// AttachmentCount 3; each single detach drops the count to 2, 1 and 0, and a second detach fails with
    /// NoSuchEntity and the exact "was not found" message.
    /// </summary>
    [Test]
    [DisplayName("iam.attach-same-managed-policy-twice-is-idempotent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-att2-");
        var path = $"/{name}/";

        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = name, Path = path, PolicyDocument = Policy })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }), "NoSuchEntity"));

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, Path = path, AssumeRolePolicyDocument = Trust });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = path });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = name, Path = path });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name }), "NoSuchEntity"));

        List<(string, Func<Task<Amazon.Runtime.AmazonWebServiceResponse>>, Func<Task<Amazon.Runtime.AmazonWebServiceResponse>>, Func<Task<int>>)> entities = 
        [
            ("role", async () => await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = name, PolicyArn = policyArn }), async () => await iam.DetachRolePolicyAsync(
                new DetachRolePolicyRequest { RoleName = name, PolicyArn = policyArn }), () => Attached(
                iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = name }).AttachedPolicies,
                policyArn)),
            ("user", async () => await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = name, PolicyArn = policyArn }), async () => await iam.DetachUserPolicyAsync(
                new DetachUserPolicyRequest { UserName = name, PolicyArn = policyArn }), () => Attached(
                iam.Paginators.ListAttachedUserPolicies(new ListAttachedUserPoliciesRequest { UserName = name }).AttachedPolicies,
                policyArn)),
            ("group", async () => await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = name, PolicyArn = policyArn }), async () => await iam.DetachGroupPolicyAsync(
                new DetachGroupPolicyRequest { GroupName = name, PolicyArn = policyArn }), () => Attached(
                iam.Paginators.ListAttachedGroupPolicies(new ListAttachedGroupPoliciesRequest { GroupName = name }).AttachedPolicies,
                policyArn)),
        ];

        int listed = 0;
        foreach (var (kind, attach, detach, count) in entities)
        {
            var first = (int)(await attach()).HttpStatusCode;
            ctx.OnCleanup(Teardown(detach, "NoSuchEntity"));
            var second = (int)(await attach()).HttpStatusCode;
            Ensure((first, second) == (200, 200), $"attaching to the {kind} twice answered {first} then {second}");
            listed = await Converge(count, 1);
            Ensure(listed == 1, $"the {kind} lists the policy {listed} times after two attaches, expected once");
        }

        var attachmentCount = await Converge(
            async () => (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.AttachmentCount!.Value,
            3);
        Ensure(attachmentCount == 3, $"AttachmentCount is {attachmentCount} after attaching twice to each of 3 entities, expected 3");

        var entitiesForPolicy = new Dictionary<string, int> { ["roles"] = 0, ["users"] = 0, ["groups"] = 0 };

        await foreach (var page in iam.Paginators.ListEntitiesForPolicy(new ListEntitiesForPolicyRequest { PolicyArn = policyArn }).Responses)
        {
            entitiesForPolicy["roles"] += (page.PolicyRoles ?? []).Count(r => r.RoleName == name);
            entitiesForPolicy["users"] += (page.PolicyUsers ?? []).Count(u => u.UserName == name);
            entitiesForPolicy["groups"] += (page.PolicyGroups ?? []).Count(g => g.GroupName == name);
        }

        Ensure(
            Py.Equal(entitiesForPolicy, new Dictionary<string, int> { ["roles"] = 1, ["users"] = 1, ["groups"] = 1 }),
            $"ListEntitiesForPolicy counts {Py.Repr(entitiesForPolicy)}, expected each entity exactly once");

        var expectedCount = 3;

        foreach (var (kind, attach, detach, count) in entities)
        {
            await detach();
            expectedCount -= 1;
            listed = await Converge(count, 0);
            Ensure(listed == 0, $"the {kind} still lists the policy {listed} time(s) after one detach");
            var now = await Converge(
                async () => (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.AttachmentCount!.Value,
                expectedCount);
            Ensure(now == expectedCount, $"AttachmentCount is {now} after detaching the {kind} once, expected {expectedCount}");
            var (code, msg) = await Error(detach);
            Ensure(code == "NoSuchEntity", $"a second detach from the {kind} gave {Py.Repr(code)}, expected NoSuchEntity");
            Ensure(msg == $"Policy {policyArn} was not found.", $"second detach from the {kind}: message {Py.Repr(msg)}");
        }
    }

    /// <summary>
    /// The (code, message) `fn` is refused with. An unexpected success raises, naming it.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");

    /// <summary>
    /// `read()` once it equals `expected`, else its last value when the budget runs out. IAM reads are
    /// eventually consistent, so convergence is asserted, never an immediate read.
    /// </summary>
    private static async Task<T> Converge<T>(Func<Task<T>> read, T expected, double budgetS = 30.0, double pollS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var value = await read();

            if (Py.Equal(value, expected) || FidelityTime.Monotonic() >= deadline)
            {
                return value;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pollS));
        }
    }

    private static async Task<int> Attached(Amazon.Runtime.IPaginatedEnumerable<AttachedPolicyType> policies, string policyArn)
    {
        var found = 0;
        await foreach (var a in policies)
        {
            if (a.PolicyArn == policyArn)
            {
                found += 1;
            }
        }

        return found;
    }
}
