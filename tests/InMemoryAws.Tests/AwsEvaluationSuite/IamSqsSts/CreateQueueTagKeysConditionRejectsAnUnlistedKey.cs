// Translated from behavioral/iam__sqs__sts/check_create_queue_tag_keys_condition_rejects_an_unlisted_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSqsSts;

/// <summary>iam__sqs__sts.create-queue-tag-keys-condition-rejects-an-unlisted-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueueTagKeysConditionRejectsAnUnlistedKey
{
    private const string Check = "create-queue-tag-keys-condition-rejects-an-unlisted-key";

    private const string GoneQueue = "AWS.SimpleQueueService.NonExistentQueue";
    private const string SessionName = "sim2real-cq-tagkeys";
    private static readonly List<string> AllowedKeys = ["sim2real", "costcenter"];

    /// <summary>
    /// With sqs:CreateQueue allowed only when ForAllValues aws:TagKeys is within {sim2real, costcenter}, a
    /// queue tagged with those keys is created and one adding a third key is refused and never exists.
    /// Reference: https://docs.aws.amazon.com/service-authorization/latest/reference/list_sqs.html
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.create-queue-tag-keys-condition-rejects-an-unlisted-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var adminSqs = ctx.Sqs;
        var account = ctx.Account;
        var region = ctx.Region;

        var roleName = FidelityContext.UniqueName("sim2real-xsvc-cqtk-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "CreateWithListedKeysOnly",
                    ["Effect"] = "Allow",
                    ["Action"] = "sqs:CreateQueue",
                    ["Resource"] = $"arn:aws:sqs:{region}:{account}:sim2real-xsvc-cqtk-*",
                    ["Condition"] = new JsonObject { ["ForAllValues:StringEquals"] = new JsonObject { ["aws:TagKeys"] = ToJson(AllowedKeys) } },
                },
                new JsonObject
                {
                    ["Sid"] = "TagOnCreate",
                    ["Effect"] = "Allow",
                    ["Action"] = "sqs:TagQueue",
                    ["Resource"] = $"arn:aws:sqs:{region}:{account}:sim2real-xsvc-cqtk-*",
                }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "tag-keys-gate", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "tag-keys-gate" }),
            "NoSuchEntity"));
        var roleSqs = ctx.Client(credentials: await Assume(ctx, $"arn:aws:iam::{account}:role/{roleName}"));

        // Positive control: tags drawn only from the listed keys satisfy the condition.
        var okName = FidelityContext.UniqueName("sim2real-xsvc-cqtk-ok-");
        ctx.OnCleanup(DeleteNamedQueue(adminSqs, okName));
        var okTags = new Dictionary<string, string> { ["sim2real"] = Check, ["costcenter"] = "cc-100" };
        string okUrl = (await RetryOn(
            () => roleSqs.CreateQueueAsync(new CreateQueueRequest { QueueName = okName, Tags = okTags! }),
            "AccessDenied",
            ctx)).QueueUrl;
        ctx.OnCleanup(Teardown(() => adminSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = okUrl }), GoneQueue));
        var live = await PollTags(adminSqs, okUrl, okTags, ctx);
        Ensure(Py.Equal(live, okTags), $"queue created under the condition should carry {Py.Repr(okTags)}, got {Py.Repr(live)}");

        // One unlisted key alongside the listed ones fails ForAllValues.
        var badName = FidelityContext.UniqueName("sim2real-xsvc-cqtk-bad-");
        ctx.OnCleanup(DeleteNamedQueue(adminSqs, badName));
        var badTags = new Dictionary<string, string> { ["sim2real"] = Check, ["costcenter"] = "cc-100", ["owner"] = "team-a" };
        var error = await Refusal(() => roleSqs.CreateQueueAsync(new CreateQueueRequest { QueueName = badName, Tags = badTags }));
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{SessionName}";
        var expected = ("AccessDenied", $"User: {caller} is not authorized to perform: sqs:createqueue on resource: arn:aws:sqs:{region}:{account}:{badName} because no identity-based policy allows the sqs:createqueue action");
        Ensure(error == expected, $"CreateQueue with an unlisted tag key: expected {Py.Repr(expected)}, got {Py.Repr(error)}");

        // Effect absent: the refused request created no queue.
        var lookup = await Refusal(() => adminSqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = badName }));
        Ensure(lookup == (GoneQueue, "The specified queue does not exist."), $"refused queue lookup: {Py.Repr(lookup)}");

        // Dropping only the unlisted key makes the identical name creatable.
        var retryTags = new Dictionary<string, string> { ["sim2real"] = Check, ["costcenter"] = "cc-200" };
        var badUrl = (await roleSqs.CreateQueueAsync(new CreateQueueRequest { QueueName = badName, Tags = retryTags! })).QueueUrl;
        ctx.OnCleanup(Teardown(() => adminSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = badUrl }), GoneQueue));
        live = await PollTags(adminSqs, badUrl, retryTags, ctx);
        Ensure(Py.Equal(live, retryTags), $"queue created after dropping the key should carry {Py.Repr(retryTags)}, got {Py.Repr(live)}");
    }

    /// <summary>
    /// A cleanup deleting queue `name` when it exists, so a wrongly accepted create is removed too.
    /// </summary>
    private static Func<Task> DeleteNamedQueue(AmazonSQSClient sqs, string name)
    {
        return Teardown(
            async () => await sqs.DeleteQueueAsync(new DeleteQueueRequest
            {
                QueueUrl = (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl,
            }),
            GoneQueue);
    }

    private static double WaitS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// Call `fn` until it stops raising `code` (IAM propagation), with bounded backoff.
    /// </summary>
    private static async Task<T> RetryOn<T>(Func<Task<T>> fn, string code, FidelityContext ctx, int attempts = 10)
    {
        var deadline = FidelityTime.Monotonic() + WaitS(ctx, 120.0);
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || attempt == attempts - 1 || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail($"call still refused with {code} after {attempts} attempts");
    }

    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        var outValue = await RetryOn(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = SessionName }),
            "AccessDenied",
            ctx);
        var c = outValue.Credentials;
        return c;
    }

    /// <summary>
    /// `(code, message)` of the error `fn` raises; a success raises naming what came back.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

    /// <summary>
    /// The queue's tags, re-read until they equal `want` or the bounded wait ends. A queue created moments
    /// ago can read as not existing until the create has propagated.
    /// </summary>
    private static async Task<Dictionary<string, string>?> PollTags(AmazonSQSClient sqs, string queueUrl, Dictionary<string, string>? want, FidelityContext ctx)
    {
        var deadline = FidelityTime.Monotonic() + WaitS(ctx, 60.0);

        while (true)
        {
            Dictionary<string, string>? live = null;
            try
            {
                live = ((await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = queueUrl })).Tags ?? []);
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != GoneQueue || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                live = null;
            }

            if (Py.Equal(live, want) || FidelityTime.Monotonic() > deadline)
            {
                return live;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
