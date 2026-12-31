#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>StartMessageMoveTask, CancelMessageMoveTask and ListMessageMoveTasks.</summary>
internal sealed partial class InternalSqsClient
{
    public StartMessageMoveTaskResponse StartMessageMoveTask(StartMessageMoveTaskRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var sourceQueueName = GetQueueNameFromArn(request.SourceArn!);
        if (!Queues.TryGetValue(sourceQueueName, out var sourceQueue))
        {
            throw new InternalResourceNotFoundException("Source queue not found.");
        }

        AuthorizeMove(sourceQueue, request.DestinationArn);

        if (_cloud.MoveTasks.Values
                .Any(t => t.SourceArn.Equals(request.SourceArn, StringComparison.OrdinalIgnoreCase) && t.Status == MoveTaskStatus.Running))
        {
            throw new InternalInvalidParameterValueException(
                "There is already a task running. Only one active task is allowed for a source queue arn at a given time.");
        }

        var deadLetterQueues =
            Queues.Values
                .Select(q => q.DeadLetterTargetArn)
                .Where(arn => arn is not null);

        if (!deadLetterQueues.Contains(sourceQueue.Arn))
        {
            throw new InternalInvalidParameterValueException("Source queue must be configured as a Dead Letter Queue.");
        }

        if (request.MaxNumberOfMessagesPerSecond is < 1 or > 500)
        {
            throw SqsRequestValidation.InvalidParameterValue(
                "Value for parameter MaxNumberOfMessagesPerSecond is invalid. Reason: You must enter a number that's between 1 and 500.");
        }

        SqsQueueResource? destinationQueue = null;
        if (request.DestinationArn is not null)
        {
            if (string.Equals(request.DestinationArn, request.SourceArn, StringComparison.Ordinal))
            {
                throw SqsRequestValidation.InvalidParameterValue("Source queue arn and destination queue arn cannot be the same.");
            }

            destinationQueue = FindQueueByArn(request.DestinationArn)
                ?? throw new InternalResourceNotFoundException("The resource that you specified for the DestinationArn parameter doesn't exist.");
            if (destinationQueue.IsFifo != sourceQueue.IsFifo)
            {
                throw SqsRequestValidation.InvalidParameterValue("The source queue and destination queue must be of the same queue type.");
            }
        }

        // In-flight messages count too: the task moves them once they become visible again.
        var counts = sourceQueue.CountMessages();
        var moveTask = new SqsMoveTask
        {
            TaskHandle = Guid.NewGuid().ToString(),
            SourceArn = sourceQueue.Arn,
            DestinationArn = destinationQueue?.Arn,
            MaxNumberOfMessagesPerSecond = request.MaxNumberOfMessagesPerSecond,
            ApproximateNumberOfMessagesToMove = counts.Visible + counts.InFlight,
            StartedTimestamp = _cloud.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds()
        };

        _cloud.MoveTasks.TryAdd(moveTask.TaskHandle, moveTask);
        moveTask.Start(_cloud);

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.StartMessageMoveTask, sourceQueue.Arn);
        return new StartMessageMoveTaskResponse
        {
            TaskHandle = moveTask.TaskHandle
        }.SetCommonProperties();
    }

    /// <summary>
    /// Moving messages takes the permissions to do it by hand: to receive and delete them, and to send them where
    /// they go, which without a destination is each queue the source is the dead-letter queue of.
    /// </summary>
    private void AuthorizeMove(SqsQueueResource source, string? destinationArn)
    {
        if (Access is null)
        {
            return;
        }

        Require(SqsActionName.StartMessageMoveTask, source.Arn, source);
        Require(SqsActionName.ReceiveMessage, source.Arn, source);
        Require(SqsActionName.DeleteMessage, source.Arn, source);
        Require(SqsActionName.GetQueueAttributes, source.Arn, source);
        if (destinationArn is not null)
        {
            Require(SqsActionName.SendMessage, destinationArn, FindQueueByArn(destinationArn));
            return;
        }

        foreach (var origin in Queues.Values.Where(q => string.Equals(q.DeadLetterTargetArn, source.Arn, StringComparison.Ordinal)))
        {
            Require(SqsActionName.SendMessage, origin.Arn, origin);
        }
    }

    private void AuthorizeOnSource(string action, string sourceArn)
    {
        if (Access is not null)
        {
            Require(action, sourceArn, FindQueueByArn(sourceArn));
        }
    }

    public CancelMessageMoveTaskResponse CancelMessageMoveTask(CancelMessageMoveTaskRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_cloud.MoveTasks.TryGetValue(request.TaskHandle!, out var task))
        {
            throw new InternalResourceNotFoundException("Task does not exist.");
        }

        AuthorizeOnSource(SqsActionName.CancelMessageMoveTask, task.SourceArn);

        // Only a running task can be cancelled; one that has settled keeps its status.
        if (!task.TryCancel())
        {
            throw SqsRequestValidation.InvalidParameterValue("Only active tasks can be cancelled.");
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.CancelMessageMoveTask, task.SourceArn);
        return new CancelMessageMoveTaskResponse
        {
            ApproximateNumberOfMessagesMoved = task.ApproximateNumberOfMessagesMoved
        }.SetCommonProperties();
    }

    public ListMessageMoveTasksResponse ListMessageMoveTasks(ListMessageMoveTasksRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.MaxResults is < 1 or > 10)
        {
            throw SqsRequestValidation.InvalidParameterValue(
                "Value for parameter MaxResults is invalid. Reason: You must enter a number that's between 1 and 10.");
        }

        AuthorizeOnSource(SqsActionName.ListMessageMoveTasks, request.SourceArn!);

        // Most recent first; SQS returns only the latest task unless MaxResults asks for more.
        var tasks = _cloud.MoveTasks.Values
            .Where(t => t.SourceArn.Equals(request.SourceArn, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.Sequence)
            .Take(request.MaxResults ?? 1)
            .Select(t => new ListMessageMoveTasksResultEntry
            {
                // A task's handle is listed only while it can still be cancelled.
                TaskHandle = t.Status == MoveTaskStatus.Running ? t.TaskHandle : null,
                SourceArn = t.SourceArn,
                DestinationArn = t.DestinationArn,
                MaxNumberOfMessagesPerSecond = t.MaxNumberOfMessagesPerSecond,
                Status = t.Status,
                FailureReason = t.FailureReason,
                StartedTimestamp = t.StartedTimestamp,
                ApproximateNumberOfMessagesMoved = t.ApproximateNumberOfMessagesMoved,
                ApproximateNumberOfMessagesToMove = t.ApproximateNumberOfMessagesToMove
            });

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.ListMessageMoveTasks, request.SourceArn);
        return new ListMessageMoveTasksResponse
        {
            Results = tasks.ToList()
        }.SetCommonProperties();
    }
}
