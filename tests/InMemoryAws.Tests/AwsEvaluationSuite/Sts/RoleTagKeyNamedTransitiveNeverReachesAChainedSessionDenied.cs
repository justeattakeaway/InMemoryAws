// Translated from behavioral/sts/check_role_tag_key_named_transitive_never_reaches_a_chained_session_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.role-tag-key-named-transitive-never-reaches-a-chained-session-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleTagKeyNamedTransitiveNeverReachesAChainedSessionDenied
{
    private const string Check = "role-tag-key-named-transitive-never-reaches-a-chained-session-denied";

    private static readonly List<IamTag> Mark = [new IamTag { Key = "sim2real", Value = Check }];
    private const string Key = "Tier";
    private const string Value = "gold";
    // AWS may append a per-request pointer to the denial's authorization details after this marker.
    private const string Pointer = ". Go to https://";

    /// <summary>
    /// A role tag cannot be made transitive: TransitiveTagKeys naming only a role tag's key is accepted,
    /// yet the chained session lacks the tag and its tag-gated GetRole is AccessDenied, while the same key
    /// and value sent as a transitive session tag are granted. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_session-tags.html
    /// </summary>
    [Test]
    [DisplayName("sts.role-tag-key-named-transitive-never-reaches-a-chained-session-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var first = FidelityContext.UniqueName("sim2real-rtk1-");
        var second = FidelityContext.UniqueName("sim2real-rtk2-");
        // Every ARN is built in the partition of the caller ARN AWS returns.
        var partition = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];
        var firstArn = $"arn:{partition}:iam::{ctx.Account}:role/{first}";
        var secondArn = $"arn:{partition}:iam::{ctx.Account}:role/{second}";

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = first,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                }),
            }),
            Tags = (List<IamTag>)[.. Mark, .. new List<IamTag> { new IamTag { Key = Key, Value = Value } }],
        });
        ctx.OnCleanup(Teardown(() => DropRole(iam, first), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = first,
            PolicyName = "hop",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"), ["Resource"] = secondArn },
                    TierGatedGetRole(firstArn)),
            }),
        });

        // A just-created role is refused as a trust principal until it propagates.
        await Granted(
            () => iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = second,
                AssumeRolePolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["AWS"] = firstArn },
                        ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                    }),
                }),
                Tags = Mark,
            }),
            "the second role was never created trusting the first role",
            "MalformedPolicyDocument");
        ctx.OnCleanup(Teardown(() => DropRole(iam, second), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = second,
            PolicyName = "read",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray((JsonNode?)TierGatedGetRole(secondArn)),
            }),
        });

        // Positive control: the key and value resent as a transitive session tag reach hop two.
        var taggedOne = await Granted(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = firstArn,
                RoleSessionName = "session-tag",
                Tags = [new StsTag { Key = Key, Value = Value }],
                TransitiveTagKeys = [Key],
            }),
            "the first role never became assumable",
            "AccessDenied");
        var taggedTwo = await Granted(
            () => AsSts(ctx, taggedOne).AssumeRoleAsync(new AssumeRoleRequest { RoleArn = secondArn, RoleSessionName = "session-tag-hop" }),
            "the second role never became assumable from the first role's session",
            "AccessDenied");
        var granted = await Granted(
            () => AsIam(ctx, taggedTwo).GetRoleAsync(new GetRoleRequest { RoleName = second }),
            "a transitive Tier session tag never satisfied the second role's GetRole",
            "AccessDenied");
        Ensure(granted.Role.Arn == secondArn, $"GetRole under the transitive session tag answered {Py.Repr(granted.Role.Arn)}");

        // The break: only the role tag's key is named transitive; no session tag is passed.
        var roleKeyOne = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = firstArn,
            RoleSessionName = "role-tag-key",
            TransitiveTagKeys = [Key],
        });
        var arnOne = roleKeyOne.AssumedRoleUser.Arn;
        Ensure(
            arnOne == $"arn:{partition}:sts::{ctx.Account}:assumed-role/{first}/role-tag-key",
            $"AssumeRole naming the role tag's key transitive answered the session {Py.Repr(arnOne)}");
        // On its own session the role tag is still a principal tag.
        var own = await Granted(
            () => AsIam(ctx, roleKeyOne).GetRoleAsync(new GetRoleRequest { RoleName = first }),
            "the first role's tag never satisfied its own session's GetRole",
            "AccessDenied");
        Ensure(own.Role.Arn == firstArn, $"own GetRole answered {Py.Repr(own.Role.Arn)}");

        var roleKeyTwo = await AsSts(ctx, roleKeyOne).AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = secondArn,
            RoleSessionName = "role-tag-key-hop",
        });
        var got = await Denial(() => AsIam(ctx, roleKeyTwo).GetRoleAsync(new GetRoleRequest { RoleName = second }));
        var expected = ("AccessDenied", $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{second}/role-tag-key-hop is not authorized to perform: iam:GetRole on resource: role {second} because no identity-based policy allows the iam:GetRole action");
        Ensure(
            got == expected,
            $"a chained session whose parent named only a role tag transitive got {Py.Repr(got)} on the Tier-gated GetRole, expected {Py.Repr(expected)}");

        // The session-tagged chain is still granted the identical call afterwards.
        var again = await AsIam(ctx, taggedTwo).GetRoleAsync(new GetRoleRequest { RoleName = second });
        Ensure(again.Role.Arn == secondArn, $"the session-tagged chain's repeated GetRole answered {Py.Repr(again.Role.Arn)}");
    }

    /// <summary>
    /// (code, decision text) of the refusal `fn` raises, without the authorization pointer. A success
    /// raises instead, naming what came back.
    /// </summary>
    private static async Task<(string, string)> Denial<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;
            var message = exc.Message;
            var (head, sep, tail) = Py.Partition(message, Pointer);

            if (!string.IsNullOrEmpty(sep))
            {
                Ensure(
                    tail.Contains("GetRequestAuthorizationDetails", StringComparison.Ordinal),
                    $"the text after the decision is not an authorization pointer: {Py.Repr(tail)}");
            }

            return (code, head.TrimEnd(".".ToCharArray()));
        }

        throw Fail($"expected a refusal, the call succeeded: {Py.Repr(result)}");
    }

    /// <summary>
    /// Call `fn`, retrying the named codes while new IAM state propagates (10 tries, backoff).
    /// </summary>
    private static async Task<T> Granted<T>(Func<Task<T>> fn, string what, params string[] codes)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!codes.Contains(exc.ErrorCode) || attempt == 9)
                {
                    throw new FidelityAssertionException($"{what}: {Py.Repr(exc)}", exc);
                }
            }

            // poll-interval: IAM propagation backoff
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1.5 * (attempt + 1), 8.0)));
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// A `service` client signing with the credentials of an AssumeRole answer.
    /// </summary>
    private static AmazonIdentityManagementServiceClient AsIam(FidelityContext ctx, AssumeRoleResponse answer)
    {
        var c = answer.Credentials;
        return ctx.IamClient(credentials: c);
    }

    /// <summary>
    /// A `service` client signing with the credentials of an AssumeRole answer.
    /// </summary>
    private static AmazonSecurityTokenServiceClient AsSts(FidelityContext ctx, AssumeRoleResponse answer)
    {
        var c = answer.Credentials;
        return ctx.StsClient(credentials: c);
    }

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var pol in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []))
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = pol });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
    }

    /// <summary>
    /// GetRole on `role_arn` for a principal whose Tier principal tag is gold, and no other.
    /// </summary>
    private static JsonNode? TierGatedGetRole(string roleArn)
    {
        return new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetRole",
            ["Resource"] = roleArn,
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{Key}"] = Value } },
        };
    }
}
