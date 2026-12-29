#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>Receipt handles, and the operations that take one: DeleteMessage and ChangeMessageVisibility, and their batches.</summary>
internal sealed partial class InternalSqsClient
{
    public DeleteMessageResponse DeleteMessage(DeleteMessageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.DeleteMessage);

        var error = DeleteByReceiptHandle(queue, request.ReceiptHandle);
        if (error is not null)
        {
            throw error;
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.DeleteMessage, queue.Arn);
        return new DeleteMessageResponse().SetCommonProperties();
    }

    public DeleteMessageBatchResponse DeleteMessageBatch(DeleteMessageBatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.DeleteMessage);

        SqsRequestValidation.ValidateBatchRequest(request.Entries, entry => entry.Id, "DeleteMessageBatchRequestEntry");

        var response = new DeleteMessageBatchResponse
        {
            Successful = [],
            Failed = []
        };

        foreach (var entry in request.Entries!)
        {
            var error = DeleteByReceiptHandle(queue, entry.ReceiptHandle, batchEntry: true);
            if (error is null)
            {
                response.Successful.Add(new DeleteMessageBatchResultEntry
                {
                    Id = entry.Id
                });
            }
            else
            {
                response.Failed.Add(new BatchResultErrorEntry
                {
                    Id = entry.Id,
                    Code = error.ErrorCode,
                    Message = error.Message,
                    SenderFault = true
                });
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.DeleteMessageBatch, queue.Arn);
        return response.SetCommonProperties();
    }

    public ChangeMessageVisibilityResponse ChangeMessageVisibility(ChangeMessageVisibilityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.ChangeMessageVisibility);

        var error = ChangeVisibilityByReceiptHandle(queue, request.ReceiptHandle, request.VisibilityTimeout.GetValueOrDefault());
        if (error is not null)
        {
            throw error;
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.ChangeMessageVisibility, queue.Arn);
        return new ChangeMessageVisibilityResponse().SetCommonProperties();
    }

    public ChangeMessageVisibilityBatchResponse ChangeMessageVisibilityBatch(ChangeMessageVisibilityBatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.ChangeMessageVisibility);

        SqsRequestValidation.ValidateBatchRequest(request.Entries, entry => entry.Id, "ChangeMessageVisibilityBatchRequestEntry");

        var response = new ChangeMessageVisibilityBatchResponse
        {
            Successful = [],
            Failed = []
        };

        foreach (var entry in request.Entries!)
        {
            var error = ChangeVisibilityByReceiptHandle(queue, entry.ReceiptHandle, entry.VisibilityTimeout.GetValueOrDefault(), batchEntry: true);
            if (error is null)
            {
                response.Successful.Add(new ChangeMessageVisibilityBatchResultEntry
                {
                    Id = entry.Id
                });
            }
            else
            {
                response.Failed.Add(new BatchResultErrorEntry
                {
                    Id = entry.Id,
                    Code = error.ErrorCode,
                    Message = error.Message,
                    SenderFault = true
                });
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.ChangeMessageVisibilityBatch, queue.Arn);
        return response.SetCommonProperties();
    }

    /// <summary>Deletes a message by receipt handle (see <see cref="SqsQueueResource.DeleteMessage"/>).</summary>
    /// <returns>The error to report, or <see langword="null"/> on success.</returns>
    /// <param name="batchEntry">
    /// For a DeleteMessageBatch entry, whose refusal of an expired handle carries the bare reason as
    /// <c>ReceiptHandleIsInvalid</c>, unlike the single call's <c>InvalidParameterValue</c>.
    /// </param>
    private static AwsServiceException? DeleteByReceiptHandle(SqsQueueResource queue, string? receiptHandle, bool batchEntry = false)
    {
        if (string.IsNullOrEmpty(receiptHandle))
        {
            return MissingReceiptHandle(batchEntry);
        }

        var outcome = queue.DeleteMessage(receiptHandle);
        return batchEntry && outcome == SqsReceiptHandleOutcome.Expired
            ? new InternalReceiptHandleIsInvalidException("The receipt handle has expired")
            : ReceiptHandleError(outcome, receiptHandle, visibilityTimeoutSeconds: 0);
    }

    /// <summary>Changes a message's visibility by receipt handle (see <see cref="SqsQueueResource.ChangeVisibility"/>).</summary>
    /// <param name="batchEntry">
    /// For a ChangeMessageVisibilityBatch entry, whose refusal of a message that is gone carries the
    /// bare reason as <c>ReceiptHandleIsInvalid</c>, unlike the single call's <c>InvalidParameterValue</c>.
    /// </param>
    /// <returns>The error to report, or <see langword="null"/> on success.</returns>
    private static AwsServiceException? ChangeVisibilityByReceiptHandle(SqsQueueResource queue, string? receiptHandle, int visibilityTimeoutSeconds,
        bool batchEntry = false)
    {
        if (string.IsNullOrEmpty(receiptHandle))
        {
            return MissingReceiptHandle(batchEntry);
        }

        try
        {
            SqsRequestValidation.ValidateVisibilityTimeout(visibilityTimeoutSeconds);
        }
        catch (AwsServiceException error)
        {
            return error;
        }

        var outcome = queue.ChangeVisibility(receiptHandle, TimeSpan.FromSeconds(visibilityTimeoutSeconds));
        return batchEntry && outcome == SqsReceiptHandleOutcome.MessageNotAvailable
            ? new InternalReceiptHandleIsInvalidException("Message does not exist or is not available for visibility timeout change")
            : ReceiptHandleError(outcome, receiptHandle, visibilityTimeoutSeconds);
    }

    /// <summary>The refusal of an absent or empty receipt handle: a batch entry words it alike under its own code.</summary>
    private static AwsServiceException MissingReceiptHandle(bool batchEntry)
    {
        var error = SqsRequestValidation.MissingParameter("ReceiptHandle");
        return batchEntry ? new InternalReceiptHandleIsInvalidException(error.Message) : error;
    }

    /// <summary>The error SQS answers a receipt handle's outcome with; <see langword="null"/> for success.</summary>
    private static AwsServiceException? ReceiptHandleError(SqsReceiptHandleOutcome outcome, string? receiptHandle, int visibilityTimeoutSeconds) => outcome switch
    {
        SqsReceiptHandleOutcome.Done => null,
        SqsReceiptHandleOutcome.Expired => new InternalInvalidParameterValueException(
            $"Value {receiptHandle} for parameter ReceiptHandle is invalid. Reason: The receipt handle has expired."),
        SqsReceiptHandleOutcome.MessageNotAvailable => new InternalInvalidParameterValueException(
            $"Value {receiptHandle} for parameter ReceiptHandle is invalid. Reason: Message does not exist or is not available for visibility timeout change."),
        SqsReceiptHandleOutcome.VisibilityCapExceeded => SqsRequestValidation.VisibilityCapExceeded(visibilityTimeoutSeconds),
        // The queue the handle was issued by no longer exists, whatever now has its name.
        SqsReceiptHandleOutcome.QueueDeleted => new InternalQueueDoesNotExistException(),
        SqsReceiptHandleOutcome.NotThisQueue => new InternalReceiptHandleIsInvalidException($"The receipt handle \"{receiptHandle}\" is not valid for this queue."),
        SqsReceiptHandleOutcome.Malformed => new InternalReceiptHandleIsInvalidException($"The input receipt handle \"{receiptHandle}\" is not a valid receipt handle."),
        _ => new InternalReceiptHandleIsInvalidException("The input receipt handle is invalid."),
    };
}
