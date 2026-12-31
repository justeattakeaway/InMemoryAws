// Translated from behavioral/iam/check_policy_arn_condition_scopes_delegated_attach_other_policy_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-arn-condition-scopes-delegated-attach-other-policy-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyArnConditionScopesDelegatedAttachOtherPolicyDenied
{
    // IAM ends a denial with a pointer to a per-request authorization id, given twice (in a console URL
    // and on its own); every other character is graded.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// An iam:PolicyARN condition limits a delegate to one managed policy: it attaches and detaches the
    /// allowed policy, while attaching another, or detaching that other once an administrator attached it,
    /// fails with AccessDenied and the exact message and leaves the attachments unchanged.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-arn-condition-scopes-delegated-attach-other-policy-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-polarn-");
        var path = $"/{baseValue}/";
        var target = $"{baseValue}-target";
        var delegateValue = $"{baseValue}-delegate";

        await iam.CreateUserAsync(new CreateUserRequest { UserName = target });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = target }));
        var harmless = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:GetUser",
                ["Resource"] = $"arn:aws:iam::*:user{path}nobody",
            }),
        });
        var pOk = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = $"{baseValue}-ok", Path = path, PolicyDocument = harmless })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = pOk }));
        var pOther = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = $"{baseValue}-other",
            Path = path,
            PolicyDocument = harmless,
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = pOther }));
        // Registered after both policies so LIFO detaches before the policy deletes run.
        ctx.OnCleanup(() => DetachAll(iam, target, (pOk, pOther)));

        var targetArn = (await iam.GetUserAsync(new GetUserRequest { UserName = target })).User.Arn;
        var delegateArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = delegateValue })).User.Arn;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = delegateValue }));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = delegateValue })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = delegateValue, AccessKeyId = key.AccessKeyId }));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = delegateValue,
            PolicyName = "delegated",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Sid"] = "Control", ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = delegateArn },
                    new JsonObject
                    {
                        ["Sid"] = "OnlyThisPolicy",
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("iam:AttachUserPolicy", "iam:DetachUserPolicy"),
                        ["Resource"] = targetArn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["iam:PolicyARN"] = pOk } },
                    }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = delegateValue, PolicyName = "delegated" }));

        var me = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        var got = await UntilAllowed(() => me.GetUserAsync(new GetUserRequest { UserName = delegateValue }), timeoutS: 120);
        Ensure(got.User.Arn == delegateArn, $"control GetUser returned {Py.Repr(got.User.Arn)}");

        // Allowed: the condition's policy, attach then detach.
        await UntilAllowed(
            () => me.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = target, PolicyArn = pOk }),
            timeoutS: 60,
            label: "attach the allowed policy");
        Ensure(
            (await Attached(iam, target)).SequenceEqual([pOk]),
            $"after the delegate's allowed attach, target has {Py.Repr(await Attached(iam, target))}");

        // Denied: any other policy ARN, and nothing is attached.
        await AssertStablyDenied(
            () => me.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = target, PolicyArn = pOther }),
            "iam:AttachUserPolicy",
            delegateArn,
            target);
        Ensure(
            (await Attached(iam, target)).SequenceEqual([pOk]),
            $"a denied attach changed the target's policies to {Py.Repr(await Attached(iam, target))}");

        await UntilAllowed(
            () => me.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = target, PolicyArn = pOk }),
            timeoutS: 60,
            label: "detach the allowed policy");
        Ensure(
            (await Attached(iam, target)).Count == 0,
            $"after the delegate's allowed detach, target still has {Py.Repr(await Attached(iam, target))}");

        // The condition also gates DETACH: an admin-attached other policy cannot be removed.
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = target, PolicyArn = pOther });
        await AssertStablyDenied(
            () => me.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = target, PolicyArn = pOther }),
            "iam:DetachUserPolicy",
            delegateArn,
            target);
        Ensure(
            (await Attached(iam, target)).SequenceEqual([pOther]),
            $"a denied detach changed the target's policies to {Py.Repr(await Attached(iam, target))}");
    }

    private static async Task<List<string>> Attached(AmazonIdentityManagementServiceClient iam, string user)
    {
        List<string> arns = [];

        await foreach (var page in iam.Paginators.ListAttachedUserPolicies(new ListAttachedUserPoliciesRequest { UserName = user }).Responses)
        {
            arns.AddRange((page.AttachedPolicies ?? []).Select(p => p.PolicyArn));
        }

        return arns.Order(StringComparer.Ordinal).ToList();
    }

    private static async Task DetachAll(AmazonIdentityManagementServiceClient iam, string user, (string, string) arns)
    {
        List<(string, AmazonServiceException)> leaks = [];

        foreach (var arn in new[] { arns.Item1, arns.Item2 })
        {
            try
            {
                await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = arn });
            }
            catch (AmazonServiceException e)
            {
                if (e.ErrorCode != "NoSuchEntity")
                {
                    leaks.Add(($"detach {arn} from {user}: {e.Message}", e));
                }
            }
        }

        if (leaks.Count > 0)
        {
            throw new FidelityAssertionException(
                string.Join("; ", leaks.Select(leak => leak.Item1)),
                leaks[0].Item2);
        }
    }

    /// <summary>
    /// Retry only on the two propagation codes a brand-new key/policy produces.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> fn, double timeoutS, string label = "control")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException e)
            {
                last = e.ErrorCode;

                if (last is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"{label}: expected ALLOWED, still {Py.Repr(last)} after {timeoutS}s");
    }

    /// <summary>
    /// (code, message) of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> DeniedCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected AccessDenied, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// `head` followed by the authorization-details pointer that ends `message`: the pointer's region and
    /// per-request authorization id are the only parts read back from it.
    /// </summary>
    private static string ExpectedDenial(string message, string head)
    {
        var found = Py.Search(AuthzTail + @"\Z", message ?? "");
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }

    private static async Task AssertStablyDenied<T>(Func<Task<T>> fn, string action, string callerArn, string targetUser, int rounds = 3)
    {
        var expected = $"User: {Py.Str(callerArn)} is not authorized to perform: {Py.Str(action)} on resource: user {Py.Str(targetUser)} because no identity-based policy allows the {Py.Str(action)} action";

        foreach (var i in Enumerable.Range(0, rounds))
        {
            var (code, msg) = await DeniedCode(fn);
            Ensure(code == "AccessDenied", $"{Py.Str(action)}: expected AccessDenied (round {i + 1}/{rounds}), got {Py.Repr(code)} {Py.Repr(msg)}");
            var want = ExpectedDenial(msg, expected);
            Ensure(msg == want, $"{Py.Str(action)}: expected message {Py.Repr(want)}, got {Py.Repr(msg)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
