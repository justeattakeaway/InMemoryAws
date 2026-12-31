// Translated from behavioral/iam__sqs__sts/check_list_queues_granted_only_by_queue_policy_denied.py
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

/// <summary>iam__sqs__sts.list-queues-granted-only-by-queue-policy-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListQueuesGrantedOnlyByQueuePolicyDenied
{
    private const string Check = "list-queues-granted-only-by-queue-policy-denied";

    private const string GoneQueue = "AWS.SimpleQueueService.NonExistentQueue";
    private const string SessionName = "sim2real-lq-qpolicy";

    /// <summary>
    /// A queue policy granting a role sqs:ListQueues and sqs:SendMessage lets it send but not list:
    /// ListQueues is refused until an identity policy grants it, then lists the queue. Reference:
    /// https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-using-identity-based-policies.html
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.list-queues-granted-only-by-queue-policy-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var adminSqs = ctx.Sqs;
        var account = ctx.Account;
        var region = ctx.Region;

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-lqqp-");
        var queueUrl = (await adminSqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => adminSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), GoneQueue));
        var queueArn = $"arn:aws:sqs:{region}:{account}:{queueName}";

        var roleName = FidelityContext.UniqueName("sim2real-xsvc-lqqp-role-");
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        // The queue policy is the only grant the role holds until the restore step below.
        JsonNode? queuePolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "RoleSendAndList",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = new JsonArray("sqs:SendMessage", "sqs:ListQueues"),
                ["Resource"] = queueArn,
            }),
        };
        // A freshly created role can be unknown to SQS's principal check for a few seconds.
        await RetryOn(
            () => adminSqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = queueUrl,
                Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(queuePolicy) },
            }),
            "InvalidAttributeValue",
            ctx);

        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn));

        // Positive control: the queue policy's SendMessage grant is honoured for the role.
        var body = $"sent-under-queue-policy-{queueName}";
        await RetryOn(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = body }), "AccessDenied", ctx);
        var received = await ReceiveBodies(adminSqs, queueUrl, ctx);
        Ensure(received.SequenceEqual([body]), $"the queue should hold exactly the role's message {Py.Repr(body)}, got {Py.Repr(received)}");

        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{SessionName}";
        var error = await Refusal(() => roleSqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = queueName }));
        var expected = ("AccessDenied", $"User: {caller} is not authorized to perform: sqs:listqueues on resource: arn:aws:sqs:{region}:{account}: because no identity-based policy allows the sqs:listqueues action");
        Ensure(error == expected, $"ListQueues granted only by the queue policy: expected {Py.Repr(expected)}, got {Py.Repr(error)}");

        // The refusal changed nothing: the queue and its policy are still in place.
        var attrs = ((await adminSqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["Policy"] })).Attributes ?? []);
        JsonNode? kept = JsonNode.Parse(attrs["Policy"])!["Statement"]![0]!["Action"];
        Ensure(
            (kept!.AsArray().Select(x => x!.GetValue<string>()).Order(StringComparer.Ordinal).ToList()).SequenceEqual([
                "sqs:ListQueues",
                "sqs:SendMessage",
            ]),
            $"queue policy actions changed: {Py.Repr(kept)}");

        // Restore: the same request succeeds once an identity policy grants sqs:ListQueues.
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "list-queues",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:ListQueues", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "list-queues" }),
            "NoSuchEntity"));
        var listed = await RetryOn(() => roleSqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = queueName }), "AccessDenied", ctx);
        var urls = (listed.QueueUrls ?? []);
        Ensure(urls.SequenceEqual([queueUrl]), $"ListQueues under the identity grant should return only {Py.Repr(queueUrl)}, got {Py.Repr(urls)}");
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
    /// Bodies read from the queue until one arrives or the bounded wait ends.
    /// </summary>
    private static async Task<List<string>> ReceiveBodies(AmazonSQSClient sqs, string queueUrl, FidelityContext ctx)
    {
        var deadline = FidelityTime.Monotonic() + WaitS(ctx, 60.0);

        while (true)
        {
            var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queueUrl,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
            })).Messages ?? []);

            if (msgs.Count > 0 || FidelityTime.Monotonic() > deadline)
            {
                return msgs.Select(m => m.Body).ToList();
            }
        }
    }
}
