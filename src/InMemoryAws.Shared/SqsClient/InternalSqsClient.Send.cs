#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>SendMessage and SendMessageBatch.</summary>
internal sealed partial class InternalSqsClient
{
    public SendMessageResponse SendMessage(SendMessageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.SendMessage);

        SqsRequestValidation.RefuseListValues(request.MessageAttributes, request.MessageSystemAttributes, SqsActionName.SendMessage);
        if (SqsRequestValidation.ValidateSend(queue, new SqsRequestValidation.SendParameters(
                request.MessageBody, request.DelaySeconds, request.MessageGroupId, request.MessageDeduplicationId,
                request.MessageAttributes, request.MessageSystemAttributes)) is { } error)
        {
            throw error;
        }

        EnsureKmsKeyExists(queue);

        var message = CreateMessage(request.MessageBody!, request.MessageAttributes, request.MessageSystemAttributes);
        var md5OfAttributes = ReferenceEquals(message.MessageAttributes, request.MessageAttributes)
            ? message.MD5OfMessageAttributes
            : SqsMessageAttributeDigest.Compute(request.MessageAttributes);
        var md5OfSystemAttributes = SqsMessageAttributeDigest.Compute(request.MessageSystemAttributes);

        if (!queue.AcceptSent(message, request.MessageGroupId, request.MessageDeduplicationId, request.DelaySeconds,
                _cloud.TimeProvider, out var original))
        {
            return new SendMessageResponse
            {
                MessageId = original.MessageId,
                SequenceNumber = original.SequenceNumber,
                MD5OfMessageBody = message.MD5OfBody,
                MD5OfMessageAttributes = md5OfAttributes,
                MD5OfMessageSystemAttributes = md5OfSystemAttributes
            }.SetCommonProperties();
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.SendMessage, queue.Arn);
        return new SendMessageResponse
        {
            MessageId = message.MessageId,
            MD5OfMessageBody = message.MD5OfBody,
            MD5OfMessageAttributes = md5OfAttributes,
            MD5OfMessageSystemAttributes = md5OfSystemAttributes,
            SequenceNumber = message.Attributes?.GetValueOrDefault("SequenceNumber")
        }.SetCommonProperties();
    }

    public SendMessageBatchResponse SendMessageBatch(SendMessageBatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.SendMessage);

        var response = new SendMessageBatchResponse
        {
            Successful = [],
            Failed = []
        };

        SqsRequestValidation.ValidateBatchRequest(request.Entries, entry => entry.Id, "SendMessageBatchRequestEntry");
        foreach (var entry in request.Entries!)
        {
            SqsRequestValidation.RefuseListValues(entry.MessageAttributes, entry.MessageSystemAttributes, SqsActionName.SendMessageBatch);
        }

        var totalSize = request.Entries!.Sum(e => SqsRequestValidation.MessageSize(e.MessageBody ?? string.Empty, e.MessageAttributes));
        if (totalSize > MaxMessageSize)
        {
            throw new InternalBatchRequestTooLongException(
                $"Batch requests cannot be longer than {MaxMessageSize} bytes. You have sent {totalSize} bytes.");
        }

        EnsureKmsKeyExists(queue);

        // Each entry is validated on its own and fails alone, except that on a FIFO queue an invalid
        // entry refuses the whole request.
        var entryErrors = new AwsServiceException?[request.Entries!.Count];
        for (var i = 0; i < request.Entries.Count; i++)
        {
            var entry = request.Entries[i];
            var entryError = SqsRequestValidation.ValidateSend(queue, new SqsRequestValidation.SendParameters(
                entry.MessageBody, entry.DelaySeconds, entry.MessageGroupId, entry.MessageDeduplicationId,
                entry.MessageAttributes, entry.MessageSystemAttributes), batchIndex: i);
            if (queue.IsFifo && entryError is not null)
            {
                throw entryError.ErrorCode is "EmptyValue" or "MissingParameter"
                    ? SqsRequestValidation.InvalidParameterValue(entryError.Message)
                    : entryError;
            }

            entryErrors[i] = entryError;
        }

        for (var i = 0; i < request.Entries.Count; i++)
        {
            var entry = request.Entries[i];
            if (entryErrors[i] is { } entryError)
            {
                response.Failed.Add(new BatchResultErrorEntry
                {
                    Id = entry.Id,
                    Code = entryError.ErrorCode,
                    Message = entryError.Message,
                    SenderFault = true
                });
                continue;
            }

            var message = CreateMessage(entry.MessageBody!, entry.MessageAttributes, entry.MessageSystemAttributes);
            var md5OfAttributes = ReferenceEquals(message.MessageAttributes, entry.MessageAttributes)
                ? message.MD5OfMessageAttributes
                : SqsMessageAttributeDigest.Compute(entry.MessageAttributes);

            var reportedMessageId = message.MessageId;

            // A FIFO duplicate is still reported as successful (matching real SQS), but carries the
            // id of the message that originally claimed the deduplication id.
            if (!queue.AcceptSent(message, entry.MessageGroupId, entry.MessageDeduplicationId, entry.DelaySeconds,
                    _cloud.TimeProvider, out var original))
            {
                reportedMessageId = original.MessageId;
                message.Attributes!["SequenceNumber"] = original.SequenceNumber!;
            }

            response.Successful.Add(new SendMessageBatchResultEntry
            {
                Id = entry.Id,
                MessageId = reportedMessageId,
                MD5OfMessageBody = message.MD5OfBody,
                MD5OfMessageAttributes = md5OfAttributes,
                MD5OfMessageSystemAttributes = SqsMessageAttributeDigest.Compute(entry.MessageSystemAttributes),
                SequenceNumber = message.Attributes?.GetValueOrDefault("SequenceNumber")
            });
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.SendMessageBatch, queue.Arn);
        return response.SetCommonProperties();
    }

    private Message CreateMessage(string messageBody, Dictionary<string, MessageAttributeValue>? messageAttributes, Dictionary<string, MessageSystemAttributeValue>? messageSystemAttributes)
    {
        // Validated by SqsRequestValidation.ValidateSend. SQS keeps a well-formed AWSTraceHeader
        // and silently drops a malformed one; it stores Number attributes in canonical form. A
        // message that names no AWSTraceHeader takes the request's X-Amzn-Trace-Id header.
        Dictionary<string, string>? attributes = null;
        if (messageSystemAttributes?.TryGetValue(InternalMessageSystemAttributeName.AWSTraceHeader, out var traceHeader) == true)
        {
            if (SqsRequestValidation.IsWellFormedTraceHeader(traceHeader))
            {
                attributes = new() { [InternalMessageSystemAttributeName.AWSTraceHeader] = traceHeader.StringValue };
            }
        }
        else if (Caller?.TraceHeader is { } requestTrace && SqsRequestValidation.IsWellFormedTraceHeader(requestTrace))
        {
            attributes = new() { [InternalMessageSystemAttributeName.AWSTraceHeader] = requestTrace };
        }

        messageAttributes = NormalizeNumberAttributes(messageAttributes);

        // SenderId is the caller's IAM user id (see SqsCaller.SenderId); the raw client and
        // unsigned requests are attributed to the cloud's CurrentAccountId. The queue stamps
        // SentTimestamp when it accepts the message (SqsQueueResource.AcceptSent).
        attributes ??= [];
        attributes[InternalMessageSystemAttributeName.SenderId] = Access?.Caller.UserId ?? (Caller ?? SqsCaller.Unsigned).SenderId(_cloud);

        var message = new Message
        {
            MessageId = Guid.NewGuid().ToString(),
            Body = messageBody,
            MD5OfBody = SqsMessageAttributeDigest.ComputeMd5Hex(messageBody),
            MessageAttributes = messageAttributes,
            MD5OfMessageAttributes = SqsMessageAttributeDigest.Compute(messageAttributes),
            Attributes = attributes
        };

        return message;
    }

    /// <summary>The attributes as stored: a copy with Number values in canonical form, when any differs.</summary>
    private static Dictionary<string, MessageAttributeValue>? NormalizeNumberAttributes(Dictionary<string, MessageAttributeValue>? messageAttributes)
    {
        if (messageAttributes is null)
        {
            return null;
        }

        Dictionary<string, MessageAttributeValue>? normalized = null;
        foreach (var (name, value) in messageAttributes)
        {
            if (value.DataType?.StartsWith("Number", StringComparison.Ordinal) != true || value.StringValue is null)
            {
                continue;
            }

            var plain = SqsRequestValidation.NormalizeNumber(value.StringValue);
            if (!string.Equals(plain, value.StringValue, StringComparison.Ordinal))
            {
                normalized ??= new Dictionary<string, MessageAttributeValue>(messageAttributes);
                normalized[name] = new MessageAttributeValue { DataType = value.DataType, StringValue = plain };
            }
        }

        return normalized ?? messageAttributes;
    }
}
