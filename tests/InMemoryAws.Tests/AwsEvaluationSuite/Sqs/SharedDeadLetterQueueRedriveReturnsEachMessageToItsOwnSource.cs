// Translated from behavioral/sqs/check_shared_dead_letter_queue_redrive_returns_each_message_to_its_own_source.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.shared-dead-letter-queue-redrive-returns-each-message-to-its-own-source</summary>
[Category("AwsEvaluationSuite")]
public sealed class SharedDeadLetterQueueRedriveReturnsEachMessageToItsOwnSource
{
    private const string Check = "shared-dead-letter-queue-redrive-returns-each-message-to-its-own-source";
    private const string QueueGone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// With one DLQ shared by two source queues, a move task with no DestinationArn returns each
    /// dead-lettered message to the queue it came from and to no other.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_StartMessageMoveTask.html
    /// </summary>
    [Test]
    [DisplayName("sqs.shared-dead-letter-queue-redrive-returns-each-message-to-its-own-source")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-shared-dlq-");
        var (dlqUrl, dlqArn) = await MakeQueue(ctx, sqs, stem + "-dl", []);
        var redrive = SqsFidelity.RedrivePolicy(dlqArn, 1);
        var (eastUrl, eastArn) = await MakeQueue(ctx, sqs, stem + "-east", new() { ["RedrivePolicy"] = redrive });
        var (westUrl, westArn) = await MakeQueue(ctx, sqs, stem + "-west", new() { ["RedrivePolicy"] = redrive });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = eastUrl, MessageBody = "order-from-east" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = westUrl, MessageBody = "order-from-west" });
        await Exhaust(sqs, eastUrl, "order-from-east");
        await Exhaust(sqs, westUrl, "order-from-west");

        var origins = await DlqSources(ctx, sqs, dlqUrl, ["order-from-east", "order-from-west"]);
        Ensure(origins.Count == 2 && origins.GetValueOrDefault("order-from-east") == eastArn && origins.GetValueOrDefault("order-from-west") == westArn,
            $"the DLQ held {SqsFidelity.Repr(origins.Keys.Order(StringComparer.Ordinal))} with sources matching east/west " +
            $"[{origins.GetValueOrDefault("order-from-east") == eastArn}, {origins.GetValueOrDefault("order-from-west") == westArn}]");

        await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn });
        var status = await TaskStatus(ctx, sqs, dlqArn);
        Ensure(status == "COMPLETED", $"the move task settled on '{status}', expected COMPLETED");
        var eastBodies = await Collect(ctx, sqs, eastUrl);
        var westBodies = await Collect(ctx, sqs, westUrl);
        Ensure(eastBodies.SequenceEqual(["order-from-east"]),
            $"the east source received {SqsFidelity.Repr(eastBodies)} after the redrive, expected only its own message");
        Ensure(westBodies.SequenceEqual(["order-from-west"]),
            $"the west source received {SqsFidelity.Repr(westBodies)} after the redrive, expected only its own message");
        foreach (var (side, url) in new[] { ("east", eastUrl), ("west", westUrl) })
        {
            var surplus = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
            Ensure(surplus.Count == 0,
                $"the {side} source later received {SqsFidelity.Repr(surplus.Select(m => m.Body))}; " +
                "the redrive must deliver one copy, to the message's own source only");
        }
    }

    /// <summary><paramref name="capS"/>, or what the runner has left less a margin for cleanup.</summary>
    private static double WaitBudget(FidelityContext ctx, double capS) => Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 60));

    private static async Task<(string Url, string Arn)> MakeQueue(FidelityContext ctx, AmazonSQSClient sqs, string name, Dictionary<string, string> attributes)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        return (url, await SqsFidelity.QueueArn(sqs, url));
    }

    /// <summary>Receive <paramref name="body"/> with a zero visibility timeout until a receive no longer returns it.</summary>
    private static async Task Exhaust(AmazonSQSClient sqs, string url, string body)
    {
        var seen = 0;
        for (var i = 0; i < 8; i++)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, VisibilityTimeout = 0, WaitTimeSeconds = 2,
            })).Messages ?? [];
            if (got.Any(m => m.Body == body))
            {
                seen++;
            }
            else if (seen > 0)
            {
                return;
            }
        }

        throw Fail($"'{body}' was received {seen} time(s) and never left its source queue");
    }

    /// <summary>Peek the DLQ (zero visibility) until every body in <paramref name="want"/> is seen; body to source ARN.</summary>
    private static async Task<Dictionary<string, string?>> DlqSources(FidelityContext ctx, AmazonSQSClient sqs, string dlqUrl, string[] want)
    {
        Dictionary<string, string?> found = [];
        var deadline = FidelityTime.StartNew();
        var budget = WaitBudget(ctx, 90);
        while (true)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = dlqUrl, MaxNumberOfMessages = 10, VisibilityTimeout = 0, WaitTimeSeconds = 1,
                MessageSystemAttributeNames = ["DeadLetterQueueSourceArn"],
            })).Messages ?? [];
            foreach (var m in got)
            {
                found[m.Body] = m.Attributes?.GetValueOrDefault("DeadLetterQueueSourceArn");
            }

            if (want.All(found.ContainsKey) || deadline.Elapsed.TotalSeconds > budget)
            {
                return found;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Poll the DLQ's newest move task until it reaches a terminal status.</summary>
    private static async Task<string?> TaskStatus(FidelityContext ctx, AmazonSQSClient sqs, string dlqArn)
    {
        var deadline = FidelityTime.StartNew();
        var budget = WaitBudget(ctx, 180);
        while (true)
        {
            var results = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
            var status = results.Count > 0 ? results[0].Status : null;
            if (status is "COMPLETED" or "FAILED" or "CANCELLED" || deadline.Elapsed.TotalSeconds > budget)
            {
                return status;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Bodies received from <paramref name="url"/> (hidden for a minute once read) until one arrives or time ends.</summary>
    private static async Task<List<string>> Collect(FidelityContext ctx, AmazonSQSClient sqs, string url)
    {
        List<string> bodies = [];
        var deadline = FidelityTime.StartNew();
        var budget = WaitBudget(ctx, 90);
        while (bodies.Count == 0 && deadline.Elapsed.TotalSeconds < budget)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, VisibilityTimeout = 60, WaitTimeSeconds = 2,
            })).Messages ?? [];
            bodies.AddRange(got.Select(m => m.Body));
        }

        return bodies;
    }
}
