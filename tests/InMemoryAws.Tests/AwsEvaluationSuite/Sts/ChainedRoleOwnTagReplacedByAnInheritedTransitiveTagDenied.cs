// Translated from behavioral/sts/check_chained_role_own_tag_replaced_by_an_inherited_transitive_tag_denied.py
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

/// <summary>sts.chained-role-own-tag-replaced-by-an-inherited-transitive-tag-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChainedRoleOwnTagReplacedByAnInheritedTransitiveTagDenied
{
    private const string Check = "chained-role-own-tag-replaced-by-an-inherited-transitive-tag-denied";

    private static readonly List<IamTag> Mark = [new IamTag { Key = "sim2real", Value = Check }];
    private const string Key = "Tier";
    private const string Value = "gold";
    private const string RoleValue = "silver";
    // AWS may append a per-request pointer to the denial's authorization details after this marker.
    private const string Pointer = ". Go to https://";

    /// <summary>
    /// A transitive session tag inherited into a chained session replaces the second role's own tag of the
    /// same key: the role-tag-gated ListRoleTags is AccessDenied there and the inherited-value-gated
    /// GetRole granted, the reverse of a chain carrying no transitive tag. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_session-tags.html
    /// </summary>
    [Test]
    [DisplayName("sts.chained-role-own-tag-replaced-by-an-inherited-transitive-tag-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var first = FidelityContext.UniqueName("sim2real-ttr1-");
        var second = FidelityContext.UniqueName("sim2real-ttr2-");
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
            Tags = Mark,
        });
        ctx.OnCleanup(Teardown(() => DropRole(iam, first), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = first,
            PolicyName = "hop",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                    ["Resource"] = secondArn,
                }),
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
                Tags = (List<IamTag>)[.. Mark, .. new List<IamTag> { new IamTag { Key = Key, Value = RoleValue } }],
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
                ["Statement"] = new JsonArray(TierGated("iam:GetRole", secondArn, Value), TierGated("iam:ListRoleTags", secondArn, RoleValue)),
            }),
        });

        // Control: with no transitive tag the second role's own tag is the session's principal tag.
        var plainOne = await Granted(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = firstArn, RoleSessionName = "no-transitive" }),
            "the first role never became assumable",
            "AccessDenied");
        var plainTwo = await Granted(
            () => AsSts(ctx, plainOne).AssumeRoleAsync(new AssumeRoleRequest { RoleArn = secondArn, RoleSessionName = "no-transitive-hop" }),
            "the second role never became assumable from the first role's session",
            "AccessDenied");
        var plainIam = AsIam(ctx, plainTwo);
        var listed = await Granted(
            () => plainIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = second }),
            "the second role's own Tier tag never satisfied its ListRoleTags",
            "AccessDenied");
        Dictionary<string, string> roleTags = (listed.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(roleTags.GetValueOrDefault(Key) == RoleValue, $"ListRoleTags answered {Py.Repr((listed.Tags ?? []))}");

        (string, string) GetRoleDenial(string session)
        {
            return ("AccessDenied", $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{second}/{session} is not authorized to perform: iam:GetRole on resource: role {second} because no identity-based policy allows the iam:GetRole action");
        }

        var got = await Denial(() => plainIam.GetRoleAsync(new GetRoleRequest { RoleName = second }));
        Ensure(
            got == GetRoleDenial("no-transitive-hop"),
            $"GetRole gated on the inherited value, in a chain with no transitive tag, got {Py.Repr(got)}");

        // The inherited transitive tag replaces the second role's own Tier tag.
        var taggedOne = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = firstArn,
            RoleSessionName = "transitive",
            Tags = [new StsTag { Key = Key, Value = Value }],
            TransitiveTagKeys = [Key],
        });
        var taggedTwo = await AsSts(ctx, taggedOne).AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = secondArn,
            RoleSessionName = "transitive-hop",
        });
        var taggedIam = AsIam(ctx, taggedTwo);
        var granted = await taggedIam.GetRoleAsync(new GetRoleRequest { RoleName = second });
        Ensure(granted.Role.Arn == secondArn, $"GetRole under the inherited transitive tag answered {Py.Repr(granted.Role.Arn)}");
        var refused = await Denial(() => taggedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = second }));
        var expected = ("AccessDenied", $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{second}/transitive-hop is not authorized to perform: iam:ListRoleTags on resource: role {second} because no identity-based policy allows the iam:ListRoleTags action");
        Ensure(
            refused == expected,
            $"ListRoleTags gated on the role's own tag value, under an inherited transitive tag of the same key, got {Py.Repr(refused)}, expected {Py.Repr(expected)}");

        // The role's own tag is unchanged, and the untagged chain is still granted its read.
        var still = await plainIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = second });
        Dictionary<string, string> kept = (still.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(kept.GetValueOrDefault(Key) == RoleValue, $"the second role's tags became {Py.Repr((still.Tags ?? []))}");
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
    /// `action` on `role_arn` for a principal whose Tier principal tag is `value` only.
    /// </summary>
    private static JsonNode? TierGated(string action, string roleArn, string value)
    {
        return new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = action,
            ["Resource"] = roleArn,
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{Key}"] = value } },
        };
    }
}
