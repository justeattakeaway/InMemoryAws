// Translated from behavioral/sts/check_trust_policy_transitive_tag_keys_condition_unlisted_key_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.trust-policy-transitive-tag-keys-condition-unlisted-key-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class TrustPolicyTransitiveTagKeysConditionUnlistedKeyDenied
{
    private static readonly List<IamTag> Label = [new IamTag { Key = "sim2real", Value = "transitive-keys-condition" }];
    private static readonly List<StsTag> SessionTags = 
    [
        new StsTag { Key = "Project", Value = "orchid" },
        new StsTag { Key = "Team", Value = "kestrel" },
    ];
    // What a new role, or the first call on freshly vended credentials, answers until it propagates.
    private static readonly (string, string) Warming = ("AccessDenied", "InvalidClientTokenId");

    /// <summary>
    /// A trust policy's ForAllValues sts:TransitiveTagKeys condition on sts:TagSession denies AssumeRole
    /// naming any other transitive key, while listed keys, no transitive keys and an unconditioned twin
    /// role are accepted.
    /// </summary>
    [Test]
    [DisplayName("sts.trust-policy-transitive-tag-keys-condition-unlisted-key-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var root = $"arn:aws:iam::{ctx.Account}:root";

        var caller = FidelityContext.UniqueName("sim2real-tkc-");
        var listed = FidelityContext.UniqueName("sim2real-tkl-");
        var twin = FidelityContext.UniqueName("sim2real-tkt-");
        var listedArn = $"arn:aws:iam::{ctx.Account}:role/{listed}";
        var twinArn = $"arn:aws:iam::{ctx.Account}:role/{twin}";

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = listed,
            Tags = Label,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Principal"] = new JsonObject { ["AWS"] = root }, ["Action"] = "sts:AssumeRole" },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["AWS"] = root },
                        ["Action"] = "sts:TagSession",
                        ["Condition"] = new JsonObject
                        {
                            ["ForAllValues:StringEquals"] = new JsonObject { ["sts:TransitiveTagKeys"] = new JsonArray((JsonNode?)"Project") },
                        },
                    }),
            }),
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = listed }), "NoSuchEntity"));

        var openTrust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = root },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = twin, AssumeRolePolicyDocument = openTrust, Tags = Label });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = twin }), "NoSuchEntity"));

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = caller, AssumeRolePolicyDocument = openTrust, Tags = Label });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = caller }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = caller,
            PolicyName = "assume-targets",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                    ["Resource"] = new JsonArray(listedArn, twinArn),
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = caller, PolicyName = "assume-targets" }),
            "NoSuchEntity"));

        var session = "tk-caller";
        Credentials vended = (await Granted(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = $"arn:aws:iam::{ctx.Account}:role/{caller}", RoleSessionName = session }),
            "the calling role never became assumable")).Credentials;
        var asCaller = ctx.StsClient(credentials: vended);

        async Task<AssumeRoleResponse> Assume(string roleArn, string name, List<string>? transitive)
        {
            var extra = transitive is null ? new AssumeRoleRequest() : new AssumeRoleRequest { TransitiveTagKeys = transitive! };

            return await asCaller.AssumeRoleAsync(
                With(extra, r =>
                {
                    r.RoleArn = roleArn;
                    r.RoleSessionName = name;
                    r.Tags = SessionTags;
                }));
        }

        var ok = await Granted(() => Assume(listedArn, "listed-key", ["Project"]), "the listed transitive key was refused");
        Ensure(
            ok.AssumedRoleUser.Arn.EndsWith($":assumed-role/{listed}/listed-key", StringComparison.Ordinal),
            $"listed-key session ARN ends {Py.Repr(Py.RSplit(ok.AssumedRoleUser.Arn, ":", 1)[^1])}");
        var other = await Granted(() => Assume(twinArn, "twin-team", ["Team"]), "the unconditioned twin refused a Team transitive key");
        Ensure(
            other.AssumedRoleUser.Arn.EndsWith($":assumed-role/{twin}/twin-team", StringComparison.Ordinal),
            $"twin session ARN ends {Py.Repr(Py.RSplit(other.AssumedRoleUser.Arn, ":", 1)[^1])}");

        var expected = ("AccessDenied", $"User: arn:aws:sts::{ctx.Account}:assumed-role/{caller}/{session} is not authorized to perform: sts:TagSession on resource: {listedArn}");

        foreach (var transitive in new[] { new List<string> { "Team" }, new List<string> { "Project", "Team" } })
        {
            var got = await Denial(() => Assume(listedArn, "unlisted-key", transitive));
            Ensure(
                got == expected,
                $"TransitiveTagKeys={Py.Repr(transitive)} against the conditioned role gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }

        // No transitive keys at all satisfies ForAllValues over an empty set.
        var bare = await Assume(listedArn, "no-transitive", null);
        Ensure(
            bare.AssumedRoleUser.Arn.EndsWith($":assumed-role/{listed}/no-transitive", StringComparison.Ordinal),
            $"no-transitive session ARN ends {Py.Repr(Py.RSplit(bare.AssumedRoleUser.Arn, ":", 1)[^1])}");
    }

    /// <summary>
    /// (code, message) of the refusal `fn` raises; raises itself when `fn` succeeds.
    /// </summary>
    private static async Task<(string, string)> Denial<T>(Func<Task<T>> fn)
    {
        T outValue = default!;
        try
        {
            outValue = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var message = exc.Message;
            // A denial may end with a pointer to its per-request authorization details; the
            // decision itself is the text before that pointer.
            var (decision, _, _) = Py.Partition(message, ". Go to https://");
            return (exc.ErrorCode, decision);
        }

        throw Fail($"expected AssumeRole to be denied, it returned {Py.Repr(outValue)}");
    }

    /// <summary>
    /// Call `fn`, retrying AccessDenied while new roles reach STS (10 attempts, backoff).
    /// </summary>
    private static async Task<T> Granted<T>(Func<Task<T>> fn, string what)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!new[] { Warming.Item1, Warming.Item2 }.Contains(exc.ErrorCode) || attempt == 9)
                {
                    throw;
                }
            }

            // No IAM read reports when a new role's trust policy is in effect; back off and retry.
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }

        throw Fail($"{what}: never granted");
    }
}
