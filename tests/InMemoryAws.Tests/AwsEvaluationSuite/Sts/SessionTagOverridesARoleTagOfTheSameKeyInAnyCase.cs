// Translated from behavioral/sts/check_session_tag_overrides_a_role_tag_of_the_same_key_in_any_case.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.session-tag-overrides-a-role-tag-of-the-same-key-in-any-case</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionTagOverridesARoleTagOfTheSameKeyInAnyCase
{
    private static readonly IamTag Owner = new IamTag { Key = "sim2real", Value = "session-tag-override" };
    // What a new role, or the first call on freshly vended credentials, answers until it propagates.
    private static readonly (string, string) Warming = ("AccessDenied", "InvalidClientTokenId");

    /// <summary>
    /// A session tag replaces the assumed role's own tag of the same key, whatever its letter case, so
    /// aws:PrincipalTag reads the session value and the role tag no longer decides.
    /// </summary>
    [Test]
    [DisplayName("sts.session-tag-overrides-a-role-tag-of-the-same-key-in-any-case")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var root = $"arn:aws:iam::{ctx.Account}:root";

        var baseValue = FidelityContext.UniqueName("sim2real-sto-");
        var gates = new[]
        {
            "red",
            "blue",
        }.ToDictionary(colour => colour, colour => FidelityContext.UniqueName($"sim2real-st{colour[0].ToString()}-"));
        Dictionary<string, string> gateArn = (gates.Select(x => (x.Key, x.Value))).ToDictionary(pair => pair.Item1, pair => $"arn:aws:iam::{ctx.Account}:role/{pair.Item2}");

        foreach (var (colour, name) in gates.Select(x => (x.Key, x.Value)))
        {
            await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = name,
                Tags = [Owner],
                AssumeRolePolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["AWS"] = root },
                        ["Action"] = "sts:AssumeRole",
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/Team"] = colour } },
                    }),
                }),
            });
            ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        }

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = baseValue,
            Tags = [Owner, new IamTag { Key = "Team", Value = "red" }],
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = root },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                }),
            }),
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = baseValue }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = baseValue,
            PolicyName = "reach-gates",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "sts:AssumeRole",
                    ["Resource"] = ToJson(gateArn.Values.Order(StringComparer.Ordinal).ToList()),
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = baseValue, PolicyName = "reach-gates" }),
            "NoSuchEntity"));

        var baseArn = $"arn:aws:iam::{ctx.Account}:role/{baseValue}";
        // The session tag key in each casing: lower, upper, the role tag's own and mixed.
        var overrides = new Dictionary<string, string> { ["lower"] = "team", ["upper"] = "TEAM", ["same-case"] = "Team", ["mixed"] = "tEAM" };
        var sessions = new Dictionary<string, List<StsTag>> { ["role-tag-only"] = [] };
        foreach (var (label, key) in overrides.Select(x => (x.Key, x.Value)))
        {
            sessions[$"override-{label}"] = [new StsTag { Key = key, Value = "blue" }];
        }

        // The gate each session's effective Team value admits, and the one it must not reach.
        Dictionary<string, string> effective = (sessions.Select(x => (x.Key, x.Value))).ToDictionary(pair => pair.Item1, pair => pair.Item2.Count > 0 ? "blue" : "red");
        var other = new Dictionary<string, string> { ["red"] = "blue", ["blue"] = "red" };
        var clients = new Dictionary<string, AmazonSecurityTokenServiceClient>();

        foreach (var (session, sessionTags) in (sessions.Select(x => (x.Key, x.Value))))
        {
            var extra = sessionTags.Count > 0 ? new AssumeRoleRequest { Tags = sessionTags } : new AssumeRoleRequest();

            var issued = (await Eventually(
                () => sts.AssumeRoleAsync(
                    With(extra, r =>
                    {
                        r.RoleArn = baseArn;
                        r.RoleSessionName = session;
                    })),
                $"the base role never became assumable as {Py.Repr(session)}")).Credentials;
            clients[session] = ctx.StsClient(credentials: issued);
        }

        // Each session reaches the gate its effective Team value names.
        foreach (var (session, colour) in effective.Select(x => (x.Key, x.Value)))
        {
            var hop = await Eventually(
                () => clients[session].AssumeRoleAsync(new AssumeRoleRequest { RoleArn = gateArn[colour], RoleSessionName = "through-gate" }),
                $"session {Py.Repr(session)} was not admitted by the {colour} gate");
            var suffix = Py.RSplit(hop.AssumedRoleUser.Arn, ":", 1)[^1];
            Ensure(
                suffix == $"assumed-role/{gates[colour]}/through-gate",
                $"the {colour} gate session from {Py.Repr(session)} has ARN suffix {Py.Repr(suffix)}");
        }

        // And neither reaches the other gate: the role tag and the session tag never both apply.
        foreach (var (session, admitted) in (effective.Select(x => (x.Key, x.Value))))
        {
            var colour = other[admitted];
            var got = await Refused(() => clients[session].AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = gateArn[colour],
                RoleSessionName = "wrong-gate",
            }));
            var expected = ("AccessDenied", $"User: arn:aws:sts::{ctx.Account}:assumed-role/{baseValue}/{session} is not authorized to perform: sts:AssumeRole on resource: {gateArn[colour]}");
            Ensure(got == expected, $"session {Py.Repr(session)} at the {colour} gate gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }
    }

    /// <summary>
    /// (code, decision text) of the error `fn` raises; raises when `fn` is accepted.
    /// </summary>
    private static async Task<(string, string)> Refused<T>(Func<Task<T>> fn)
    {
        T outValue = default!;
        try
        {
            outValue = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var text = exc.Message;
            // Strip the optional pointer to per-request authorization details after the decision.
            return (exc.ErrorCode, Py.Partition(text, ". Go to https://").Item1);
        }

        throw Fail($"expected a denial, AssumeRole returned {Py.Repr(outValue)}");
    }

    /// <summary>
    /// `fn()` retried on AccessDenied while new roles propagate; 10 attempts with backoff.
    /// </summary>
    private static async Task<T> Eventually<T>(Func<Task<T>> fn, string what)
    {
        var wait = 1.0;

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

            // IAM offers nothing to poll for a role becoming assumable; back off, then retry.
            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 8.0);
        }

        throw Fail($"{what}: never granted");
    }
}
