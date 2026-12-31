// Translated from behavioral/iam__sns/check_xsvc_iam_2_sns_topic_policy_only_authorizes_publish.py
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

/// <summary>iam__sns.xsvc-iam-2-sns-topic-policy-only-authorizes-publish</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2SnsTopicPolicyOnlyAuthorizesPublish
{
    private const string Check = "xsvc-iam-2-sns-topic-policy-only-authorizes-publish";

    // Tags that attribute any leftover resource to this check.
    private static readonly List<SnsTag> ResTags =
    [
        new SnsTag { Key = "sim2real", Value = "true" },
        new SnsTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// A topic policy naming a same-account user alone authorizes Publish: the policy-less user is refused
    /// AuthorizationError under the default topic policy and gets a MessageId once SetTopicAttributes
    /// grants its ARN sns:Publish.
    /// </summary>
    [Test]
    [DisplayName("iam__sns.xsvc-iam-2-sns-topic-policy-only-authorizes-publish")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sns = ctx.Sns;

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Tags = ResTags,
            Name = FidelityContext.UniqueName("sim2real-xsvc-sns-tp-"),
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));
        var (user, userArn, asUser) = await MintUser(ctx, iam, "sim2real-xsvc-sns-tp-");

        var defaultValue = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? [])["Policy"]);
        Ensure(
            Py.Equal(defaultValue?["Id"], "__default_policy_ID"),
            $"a new topic must carry AWS's default policy before any SetTopicAttributes; got {Py.Repr(defaultValue)}");

        async Task<string> Publish()
        {
            return await Outcome(() => asUser.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"probe-{Guid.NewGuid()}" }));
        }

        // --- State 1: default topic policy, no identity policy. Settling on the EXACT code also
        // waits out the fresh key's InvalidClientTokenId window.
        await Settle(Publish, "AuthorizationError", description: "Publish by a policy-less user against the default topic policy");
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []).Count == 0,
            "user must have no inline policy");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "user must have no attached policy");

        // --- State 2: change ONE thing -- a topic policy naming this user.
        var topicPolicy = Policy(new JsonObject
        {
            ["Sid"] = "TopicPolicyOnly",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = userArn },
            ["Action"] = "sns:Publish",
            ["Resource"] = topic,
        });
        await Settle(
            () => Outcome(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
            {
                TopicArn = topic,
                AttributeName = "Policy",
                AttributeValue = topicPolicy,
            })),
            "OK",
            description: "SetTopicAttributes naming the new user",
            streak: 1);
        var stored = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? [])["Policy"]);
        Ensure(
            Py.Equal(stored!["Statement"]!.AsArray().Select(s => s?["Sid"]).ToList(), new List<JsonNode?> { "TopicPolicyOnly" }),
            $"the stored topic policy must be exactly the one statement installed; got {Py.Repr(stored)}");

        await Settle(Publish, "OK", description: "Publish once the topic policy names the user");
        var message = $"payload-{Guid.NewGuid()}";
        var resp = await asUser.PublishAsync(new PublishRequest { TopicArn = topic, Message = message });
        var mid = resp.MessageId;
        Ensure(
            mid is not null && mid.Length == 36 && mid.Count(c => c == '-') == 4,
            $"an authorized Publish must return a UUID MessageId; got {Py.Repr(resp)}");

        // The identity side never changed: the grant came from the topic policy alone.
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []).Count == 0,
            "user acquired an inline policy; the positive would not isolate the topic policy");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "user acquired an attached policy; the positive would not isolate the topic policy");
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
    private static async Task<string> Outcome<T>(Func<Task<T>> fn)
    {
        var code = await ErrorCode(fn);
        return code == "UNEXPECTED_SUCCESS" ? "OK" : code;
    }

    /// <summary>
    /// Poll until probe() returns `want` on `streak` CONSECUTIVE calls. IAM is eventually consistent and
    /// exposes no API that reports a key or a grant as effective, so the operation is its own observable.
    /// Settling on the EXACT outcome means a not-yet-live access key (InvalidClientTokenId) can never be
    /// read as the authorization verdict.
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
