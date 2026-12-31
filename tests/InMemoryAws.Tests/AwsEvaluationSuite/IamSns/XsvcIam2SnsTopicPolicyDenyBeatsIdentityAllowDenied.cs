// Translated from behavioral/iam__sns/check_xsvc_iam_2_sns_topic_policy_deny_beats_identity_allow_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSns;

/// <summary>iam__sns.xsvc-iam-2-sns-topic-policy-deny-beats-identity-allow-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2SnsTopicPolicyDenyBeatsIdentityAllowDenied
{
    private const string Check = "xsvc-iam-2-sns-topic-policy-deny-beats-identity-allow-denied";

    // Tags that attribute any leftover resource to this check.
    private static readonly List<SnsTag> ResTags =
    [
        new SnsTag { Key = "sim2real", Value = "true" },
        new SnsTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// An explicit Deny in the topic policy beats the caller's identity Allow: the named user's Publish
    /// flips to AuthorizationError while a control user with the same Allow keeps publishing. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_evaluation-logic.html
    /// </summary>
    [Test]
    [DisplayName("iam__sns.xsvc-iam-2-sns-topic-policy-deny-beats-identity-allow-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sns = ctx.Sns;

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Tags = ResTags,
            Name = FidelityContext.UniqueName("sim2real-xsvc-sns-dw-"),
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));

        var allowDoc = Policy(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sns:Publish", ["Resource"] = topic });
        var (denyUser, denyArn, asDeny) = await MintUser(ctx, iam, "sim2real-xsvc-sns-dn-");
        var (ctlUser, ctlArn, asCtl) = await MintUser(ctx, iam, "sim2real-xsvc-sns-ct-");

        foreach (var u in new[] { denyUser, ctlUser })
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = u, PolicyName = "publish-this-topic", PolicyDocument = allowDoc });
        }

        async Task<string> Publish(AmazonSimpleNotificationServiceClient client)
        {
            return await Outcome(() => client.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"probe-{Guid.NewGuid()}" }));
        }

        // --- State 1: identity Allow, default topic policy -> both publish.
        await Settle(() => Publish(asDeny), "OK", description: "Publish by the to-be-denied user, before the Deny");
        await Settle(() => Publish(asCtl), "OK", description: "Publish by the control user, before the Deny");

        // --- State 2: change ONE thing -- the topic policy becomes a Deny naming only the first user.
        var denyPolicy = Policy(new JsonObject
        {
            ["Sid"] = "DenyOneUser",
            ["Effect"] = "Deny",
            ["Principal"] = new JsonObject { ["AWS"] = denyArn },
            ["Action"] = "sns:Publish",
            ["Resource"] = topic,
        });
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topic, AttributeName = "Policy", AttributeValue = denyPolicy });
        await Settle(
            () => Publish(asDeny),
            "AuthorizationError",
            description: "Publish by a user whose identity Allow is overridden by a topic Deny");

        foreach (var i in Enumerable.Range(0, 3))
        {
            var pair = (await Publish(asDeny), await Publish(asCtl));
            Ensure(
                pair == ("AuthorizationError", "OK"),
                $"sample {i}: (denied user, control user) were {Py.Repr(pair)}; expected ('AuthorizationError', 'OK') -- the topic Deny must win for its principal only");
        }

        // The identity Allow is still present and identical for both users: Deny won, Allow did not vanish.
        foreach (var u in new[] { denyUser, ctlUser })
        {
            JsonNode? doc = Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = u, PolicyName = "publish-this-topic" })).PolicyDocument);
            JsonNode? stmt = doc!["Statement"] is JsonArray ? doc!["Statement"]![0] : doc!["Statement"];
            Ensure(
                Py.Equal((stmt!["Effect"], stmt!["Action"], stmt!["Resource"]), ("Allow", "sns:Publish", topic)),
                $"{u}'s identity Allow changed: {Py.Repr(doc)}");
        }

        var stored = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? [])["Policy"]);
        Ensure(
            Py.Equal(
                stored!["Statement"]!.AsArray().Select(s => (s!["Sid"], s!["Effect"])).ToList(),
                new List<(JsonNode?, JsonNode?)> { ("DenyOneUser", "Deny") }),
            $"topic policy must be exactly the one Deny statement; got {Py.Repr(stored)}");
    }

    /// <summary>
    /// The captured AWS error code, or a sentinel that cannot be mistaken for one on success.
    /// </summary>
    private static async Task<string> ErrorCode(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode;
        }

        return "UNEXPECTED_SUCCESS";
    }

    /// <summary>
    /// 'OK' when the real signed call succeeds, else its exact AWS error code.
    /// </summary>
    private static async Task<string> Outcome(Func<Task<PublishResponse>> fn)
    {
        var code = await ErrorCode(fn);
        return code == "UNEXPECTED_SUCCESS" ? "OK" : code;
    }

    /// <summary>
    /// Poll until probe() returns `want` on `streak` consecutive calls (IAM is eventually consistent);
    /// settling on the exact outcome keeps InvalidClientTokenId from reading as a verdict.
    /// </summary>
    private static async Task<List<string>> Settle(Func<Task<string>> probe, string want, string description, int streak = 3, int timeoutS = 120, int intervalS = 2)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        List<string> seen = [];
        var run = 0;

        while (true)
        {
            var got = await probe();
            seen.Add(got);
            run = got == want ? run + 1 : 0;

            if (run >= streak)
            {
                return seen;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail(
                    $"{description}: wanted {Py.Repr(want)} {streak}x in a row within {timeoutS}s; last observations {Py.Repr(seen.TakeLast(12).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static string Policy(params JsonNode?[] statements)
    {
        return Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements.ToList()) });
    }

    /// <summary>
    /// Undo everything a check may have hung on a user, then delete it.
    /// </summary>
    private static async Task PurgeUser(AmazonIdentityManagementServiceClient iam, string user)
    {
        foreach (var fn in new[]
        {
            async () =>
            {
                foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []))
                {
                    await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = p });
                }
            },
            async () =>
            {
                foreach (var p in ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user })).AttachedPolicies ?? []))
                {
                    await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = p.PolicyArn });
                }
            },
            async () =>
            {
                foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = k.AccessKeyId });
                }
            },
        })
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        try
        {
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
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
    /// A fresh IAM user with NO policy and one access key; returns (name, arn, sns client as it).
    /// </summary>
    private static async Task<(string, string, AmazonSimpleNotificationServiceClient)> MintUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = IamTags(ResTags) })).User.Arn;
        ctx.OnCleanup(() => PurgeUser(iam, name));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        var client = ctx.SnsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        return (name, arn, client);
    }
}
