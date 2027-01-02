using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using InMemoryAws.Sns.Model;
using InMemoryAws.Sqs.Model;
using Microsoft.AspNetCore.Http;
using StartMessageMoveTaskRequest = InMemoryAws.Sqs.Model.StartMessageMoveTaskRequest;
using CancelMessageMoveTaskRequest = InMemoryAws.Sqs.Model.CancelMessageMoveTaskRequest;

namespace InMemoryAws.Server;

internal static class DashboardApi
{
    public static IResult GetState(CloudRegistry registry, string? account, string? region)
    {
        var cloud = ResolveCloud(registry, account);
        var currentAccount = account ?? registry.DefaultAccountId;
        return Results.Json(BuildState(cloud, ResolveRegion(cloud, region), registry.AccountIds, currentAccount), DashboardJsonContext.Default.CloudState);
    }

    public static IResult StreamState(CloudRegistry registry, string? account, string? region, CancellationToken cancellationToken)
    {
        return TypedResults.ServerSentEvents(GenerateStateEvents(registry, account, region, cancellationToken), eventType: "state");
    }

    public static IResult GetQueueMessages(CloudRegistry registry, string? account, string? region, string queueName)
    {
        var cloud = ResolveCloud(registry, account);

        if (!ResolveRegion(cloud, region).Queues.TryGetValue(queueName, out var queue))
        {
            return Results.NotFound("Queue not found");
        }

        var contents = queue.Peek();
        var result = new QueueMessages
        {
            QueueName = queue.Name,
            PendingMessages = contents.Waiting.Select(m => ToMessageInfo(m, inFlight: false, queue.IsFifo)).ToList(),
            InFlightMessages = contents.InFlight.Select(m => ToMessageInfo(m, inFlight: true, queue.IsFifo)).ToList()
        };

        return Results.Json(result, DashboardJsonContext.Default.QueueMessages);
    }

    /// <summary>What an account's cloud let through that strict IAM enforcement would refuse.</summary>
    public static IResult GetIamAudit(CloudRegistry registry, string? account) =>
        Results.Json(ResolveCloud(registry, account).IamAudit.Entries, DashboardJsonContext.Default.IReadOnlyListIamAuditEntry);

    public static IResult ClearIamAudit(CloudRegistry registry, string? account)
    {
        ResolveCloud(registry, account).IamAudit.Clear();
        return Results.NoContent();
    }

    private static InMemoryAwsCloud ResolveCloud(CloudRegistry registry, string? account)
    {
        if (!string.IsNullOrEmpty(account))
        {
            return registry.GetOrCreate(account);
        }

        return registry.DefaultCloud;
    }

    /// <summary>The resources of <paramref name="region"/> in <paramref name="cloud"/>; the cloud's own region when none is named.</summary>
    private static AwsRegionResources ResolveRegion(InMemoryAwsCloud cloud, string? region) => cloud.Region(region);

    /// <summary>
    /// The regions that hold anything, and always the cloud's own and the one being viewed (so the
    /// dashboard can still switch away from a region that has emptied), in order.
    /// </summary>
    private static List<string> RegionsInUse(InMemoryAwsCloud cloud, string viewedRegion) =>
        cloud.Regions
            .Where(r => !r.Queues.IsEmpty || !r.Topics.IsEmpty || !r.EventBuses.IsEmpty)
            .Select(r => r.Region)
            .Concat(SubscriptionsOf(cloud).Select(s => s.Topic.Region))
            .Append(cloud.CurrentRegion)
            .Append(viewedRegion)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The subscriptions that concern the account of <paramref name="cloud"/>, in every region: those to its topics, those
    /// it owns to other accounts' topics, and those other accounts own that deliver to its queues. Not the <c>Deleted</c> ones.
    /// </summary>
    private static IEnumerable<SnsSubscription> SubscriptionsOf(InMemoryAwsCloud cloud) =>
        (cloud.Accounts?.Ids ?? [cloud.CurrentAccountId])
            .Select(cloud.FindAccount)
            .OfType<InMemoryAwsCloud>()
            .SelectMany(c => c.Regions)
            .SelectMany(r => r.Topics.Values)
            .SelectMany(t => t.Subscriptions)
            .Where(s => s.DeletedUntil is null
                && (ReferenceEquals(s.Topic.Cloud, cloud) || ReferenceEquals(s.Owner, cloud) || s.EndPointAccount == cloud.CurrentAccountId));

    private static async IAsyncEnumerable<string> GenerateStateEvents(
        CloudRegistry registry,
        string? account,
        string? region,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var lastJson = "";

        while (!cancellationToken.IsCancellationRequested)
        {
            var cloud = ResolveCloud(registry, account);
            var currentAccount = account ?? registry.DefaultAccountId;
            var state = BuildState(cloud, ResolveRegion(cloud, region), registry.AccountIds, currentAccount);
            var json = JsonSerializer.Serialize(state, DashboardJsonContext.Default.CloudState);

            if (json != lastJson)
            {
                lastJson = json;
                yield return json;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }
    }

    private static CloudState BuildState(InMemoryAwsCloud cloud, AwsRegionResources resources, List<string> accounts, string currentAccount)
    {
        return new CloudState
        {
            Accounts = accounts,
            CurrentAccount = currentAccount,
            Regions = RegionsInUse(cloud, resources.Region),
            CurrentRegion = resources.Region,

            Queues = resources.Queues.Values.Select(q => (Queue: q, Counts: q.CountMessages())).Select(q => new QueueInfo
            {
                Name = q.Queue.Name,
                Arn = q.Queue.Arn,
                Url = q.Queue.Url,
                IsFifo = q.Queue.IsFifo,
                MessagesAvailable = q.Counts.Visible,
                MessagesInFlight = q.Counts.InFlight,
                VisibilityTimeoutSeconds = (int)q.Queue.VisibilityTimeout.TotalSeconds,
                HasDeadLetterQueue = q.Queue.DeadLetterTargetArn is not null,
                DeadLetterQueueName = Arn.TryParse(q.Queue.DeadLetterTargetArn, out var deadLetterArn) ? deadLetterArn.Resource : null,
                MaxReceiveCount = q.Queue.MaxReceiveCount
            }).OrderBy(q => q.Name).ToList(),

            Topics = resources.Topics.Values.Select(t => new TopicInfo
            {
                Name = t.Name,
                Arn = t.Arn
            }).OrderBy(t => t.Name).ToList(),

            // A subscription is in its topic's region, wherever its queue is.
            Subscriptions = SubscriptionsOf(cloud).Where(s => s.Topic.Region == resources.Region).Select(s => new SubscriptionInfo
            {
                SubscriptionArn = s.SubscriptionArn,
                TopicArn = s.TopicArn,
                Endpoint = s.EndPoint,
                Protocol = s.Protocol,
                Raw = s.Raw,
                FilterPolicy = string.IsNullOrEmpty(s.FilterPolicy) ? null : s.FilterPolicy
            }).ToList(),

            MoveTasks = cloud.MoveTasks.Values
                .Where(t => string.Equals(Arn.RegionOf(t.SourceArn), resources.Region, StringComparison.Ordinal))
                .Select(t => new MoveTaskInfo
            {
                TaskHandle = t.TaskHandle,
                SourceArn = t.SourceArn,
                DestinationArn = t.DestinationArn,
                Status = t.Status,
                ApproximateNumberOfMessagesMoved = t.ApproximateNumberOfMessagesMoved,
                ApproximateNumberOfMessagesToMove = t.ApproximateNumberOfMessagesToMove
            }).ToList(),

            RecentOperations = cloud.UsageTrackingEnabled
                ? cloud.UsageTracker.Operations
                    .OrderByDescending(o => o.Timestamp)
                    .Take(MaxShown)
                    .Select(o => new OperationInfo
                    {
                        Service = o.Service,
                        Action = o.Action,
                        ResourceArn = o.ResourceArn,
                        Timestamp = o.Timestamp,
                        Success = o.Success,
                        ErrorCode = o.ErrorCode,
                        Principal = o.Principal,
                        Authorization = o.Authorization,
                        AuthorizationReason = o.AuthorizationReason,
                    })
                    .ToList()
                : null,

            IamEnforcement = cloud.IamEnforcement,
            IamAudit = cloud.IamAudit.Entries
                .OrderByDescending(entry => entry.LastSeen)
                .Take(MaxShown)
                .ToList(),
            IamAuditCount = cloud.IamAudit.Entries.Count,
            IamAuditDropped = cloud.IamAudit.DroppedCount,
        };
    }

    /// <summary>The most operations, or audit entries, the dashboard shows: the latest.</summary>
    private const int MaxShown = 200;

    public static IResult DeleteMessage(CloudRegistry registry, string? account, string? region, string queueName, string messageId)
    {
        var cloud = ResolveCloud(registry, account);

        if (!ResolveRegion(cloud, region).Queues.TryGetValue(queueName, out var queue))
        {
            return Results.NotFound("Queue not found");
        }

        if (queue.RemoveMessage(messageId))
        {
            cloud.RecordOperation(DashboardService, "DeleteMessage", queue.Arn);
            return Results.NoContent();
        }

        return Results.NotFound("Message not found");
    }

    public static IResult StartRedrive(CloudRegistry registry, string? account, string? region, string queueName)
    {
        var cloud = ResolveCloud(registry, account);

        if (!ResolveRegion(cloud, region).Queues.TryGetValue(queueName, out var queue))
        {
            return Results.NotFound("Queue not found");
        }

        var sqsClient = new InternalSqsClient(cloud, region);
        try
        {
            var response = sqsClient.StartMessageMoveTask(new StartMessageMoveTaskRequest
            {
                SourceArn = queue.Arn
            });

            cloud.RecordOperation(DashboardService, "StartMessageMoveTask", queue.Arn);
            return Results.Json(
                new RedriveResponse { TaskHandle = response.TaskHandle! },
                DashboardJsonContext.Default.RedriveResponse);
        }
        catch (AwsServiceException ex)
        {
            return Results.BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    public static IResult CancelRedrive(CloudRegistry registry, string? account, string? region, string taskHandle)
    {
        var cloud = ResolveCloud(registry, account);

        var sqsClient = new InternalSqsClient(cloud, region);
        try
        {
            sqsClient.CancelMessageMoveTask(new CancelMessageMoveTaskRequest
            {
                TaskHandle = taskHandle
            });

            cloud.RecordOperation(DashboardService, "CancelMessageMoveTask", cloud.MoveTasks.TryGetValue(taskHandle, out var task) ? task.SourceArn : null);
            return Results.NoContent();
        }
        catch (AwsServiceException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    /// <summary>The service that what is done from the dashboard is recorded under.</summary>
    private const string DashboardService = "Dashboard";

    /// <summary>The message group the dashboard publishes to a FIFO topic in.</summary>
    private const string DashboardMessageGroupId = "dashboard";

    public static async Task<IResult> PublishToTopic(CloudRegistry registry, string? account, string? region, string topicName, HttpContext ctx)
    {
        var cloud = ResolveCloud(registry, account);

        if (!ResolveRegion(cloud, region).Topics.TryGetValue(topicName, out var topic))
        {
            return Results.NotFound("Topic not found");
        }

        var body = await ctx.Request.ReadFromJsonAsync(DashboardJsonContext.Default.PublishTopicRequest).ConfigureAwait(false);
        if (body is null || string.IsNullOrEmpty(body.Message))
        {
            return Results.BadRequest("Message is required");
        }

        var snsClient = new InternalSnsClient(cloud, region);
        PublishResponse response;
        try
        {
            response = snsClient.Publish(new PublishRequest
            {
                TopicArn = topic.Arn,
                Message = body.Message,
                Subject = body.Subject,
                // A FIFO topic needs a message group, and a deduplication id unless it deduplicates by
                // content: each publish from the dashboard is a distinct message in one group.
                MessageGroupId = topic.IsFifo ? DashboardMessageGroupId : null,
                MessageDeduplicationId = topic.IsFifo ? Guid.NewGuid().ToString("N") : null,
            });
        }
        catch (AwsServiceException ex)
        {
            return Results.BadRequest(ex.Message);
        }

        cloud.RecordOperation(DashboardService, "Publish", topic.Arn);
        return Results.Json(
            new PublishTopicResponse { MessageId = response.MessageId! },
            DashboardJsonContext.Default.PublishTopicResponse);
    }

    private static MessageInfo ToMessageInfo(Message msg, bool inFlight, bool fifo)
    {
        // Assign a stable MessageId if the message doesn't have one (e.g. SNS-delivered messages)
        msg.MessageId ??= Guid.NewGuid().ToString();
        return new MessageInfo
        {
            MessageId = msg.MessageId,
            Body = msg.Body!,
            InFlight = inFlight,
            // Shown for FIFO messages, whose group orders them; a standard message's group only spreads load.
            MessageGroupId = fifo ? msg.Attributes?.GetValueOrDefault(InternalMessageSystemAttributeName.MessageGroupId) : null,
            Attributes = msg.Attributes is { Count: > 0 } ? msg.Attributes : null,
            MessageAttributes = msg.MessageAttributes is { Count: > 0 }
                ? msg.MessageAttributes.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value.StringValue ?? "")
                : null
        };
    }

    // DTOs

    internal sealed class CloudState
    {
        public required List<string> Accounts { get; init; }
        public required string CurrentAccount { get; init; }
        public required List<string> Regions { get; init; }
        public required string CurrentRegion { get; init; }
        public required List<QueueInfo> Queues { get; init; }
        public required List<TopicInfo> Topics { get; init; }
        public required List<SubscriptionInfo> Subscriptions { get; init; }
        public required List<MoveTaskInfo> MoveTasks { get; init; }
        public List<OperationInfo>? RecentOperations { get; init; }
        public required IamEnforcement IamEnforcement { get; init; }
        public required List<IamAuditEntry> IamAudit { get; init; }
        public required int IamAuditCount { get; init; }
        public required long IamAuditDropped { get; init; }
    }

    internal sealed class QueueInfo
    {
        public required string Name { get; init; }
        public required string Arn { get; init; }
        public required string Url { get; init; }
        public required bool IsFifo { get; init; }
        public required int MessagesAvailable { get; init; }
        public required int MessagesInFlight { get; init; }
        public required int VisibilityTimeoutSeconds { get; init; }
        public required bool HasDeadLetterQueue { get; init; }
        public string? DeadLetterQueueName { get; init; }
        public int? MaxReceiveCount { get; init; }
    }

    internal sealed class TopicInfo
    {
        public required string Name { get; init; }
        public required string Arn { get; init; }
    }

    internal sealed class SubscriptionInfo
    {
        public required string SubscriptionArn { get; init; }
        public required string TopicArn { get; init; }
        public required string Endpoint { get; init; }
        public required string Protocol { get; init; }
        public required bool Raw { get; init; }
        public string? FilterPolicy { get; init; }
    }

    internal sealed class QueueMessages
    {
        public required string QueueName { get; init; }
        public required List<MessageInfo> PendingMessages { get; set; }
        public required List<MessageInfo> InFlightMessages { get; init; }
    }

    internal sealed class MessageInfo
    {
        public required string MessageId { get; init; }
        public required string Body { get; init; }
        public required bool InFlight { get; init; }
        public string? MessageGroupId { get; init; }
        public Dictionary<string, string>? Attributes { get; init; }
        public Dictionary<string, string>? MessageAttributes { get; init; }
    }

    internal sealed class OperationInfo
    {
        public required string Service { get; init; }
        public required string Action { get; init; }
        public string? ResourceArn { get; init; }
        public required DateTimeOffset Timestamp { get; init; }
        public required bool Success { get; init; }
        public string? ErrorCode { get; init; }
        public string? Principal { get; init; }
        public required ApiAuthorization Authorization { get; init; }
        public string? AuthorizationReason { get; init; }
    }

    internal sealed class PublishTopicRequest
    {
        public required string Message { get; init; }
        public string? Subject { get; init; }
    }

    internal sealed class PublishTopicResponse
    {
        public required string MessageId { get; init; }
    }

    internal sealed class MoveTaskInfo
    {
        public required string TaskHandle { get; init; }
        public required string SourceArn { get; init; }
        public string? DestinationArn { get; init; }
        public required string Status { get; init; }
        public required int ApproximateNumberOfMessagesMoved { get; init; }
        public required int ApproximateNumberOfMessagesToMove { get; init; }
    }

    internal sealed class RedriveResponse
    {
        public required string TaskHandle { get; init; }
    }
}
