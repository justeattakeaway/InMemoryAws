using InMemoryAws.Iam;
using InMemoryAws.DynamoDbStreams.Model;
using Stream = InMemoryAws.DynamoDbStreams.Model.Stream;

namespace InMemoryAws.DynamoDb;

/// <summary>
/// In-memory DynamoDB Streams: ListStreams, DescribeStream, GetShardIterator and GetRecords over
/// the streams of one region's tables.
/// </summary>
internal sealed class InternalDynamoDbStreamsClient
{
    private static readonly TimeSpan IteratorLifetime = TimeSpan.FromMinutes(15);

    private readonly InMemoryAwsCloud _cloud;
    private readonly AwsRegionResources _resources;

    internal InternalDynamoDbStreamsClient(InMemoryAwsCloud cloud, string? region = null)
    {
        _cloud = cloud;
        _resources = cloud.Region(region);
    }

    /// <summary>What the request's caller may do; <see langword="null"/> when it is the account's root user, or made no HTTP request.</summary>
    internal CallerAccess? Access { get; init; }

    private DynamoDbStore Store => _resources.DynamoDb;

    /// <summary>The store, under its lock, with what DynamoDB Streams no longer keeps forgotten.</summary>
    private DynamoDbStore TrimmedStore()
    {
        Store.TrimStreams(_cloud.TimeProvider.GetUtcNow());
        return Store;
    }

    /// <summary>
    /// Refuses the request with <c>AccessDeniedException</c> unless the policies of a caller the cloud's IAM
    /// knows, and the stream's own, if any, let it do <paramref name="action"/>.
    /// </summary>
    private void Require(string action, string? streamArn)
    {
        if (Access is not { } access)
        {
            return;
        }

        var resource = string.IsNullOrEmpty(streamArn) ? "*" : streamArn!;
        var stream = Store.Streams.TryGetValue(resource, out var found) ? found : null;
        var name = "dynamodb:" + action;
        if (access.Refusal(
                name,
                resource,
                stream?.ResourcePolicy.Applied(_cloud.TimeProvider.GetUtcNow()).Policy,
                context => context.SetResourceTags(stream?.Tags ?? [])) is { } refusal)
        {
            throw DynamoDbErrors.AccessDenied(access.Denied(name, resource, refusal));
        }
    }

    private DynamoStream FindStream(string? arn) =>
        arn is not null && Store.Streams.TryGetValue(arn, out var stream)
            ? stream
            : throw DynamoDbErrors.ResourceNotFound($"Requested resource not found: Stream: {arn} not found");

    public ListStreamsResponse ListStreams(ListStreamsRequest request)
    {
        if (request.Limit is > 100)
        {
            throw DynamoDbErrors.InvalidParameter("Limit cannot be greater than the maximum allowed size: 100");
        }

        lock (Store.Gate)
        {
            Require("ListStreams", $"arn:aws:dynamodb:{_resources.Region}:{_cloud.CurrentAccountId}:table/{request.TableName ?? "*"}/stream/*");
            var streams = TrimmedStore().Streams.Values
                .Where(s => request.TableName is null || string.Equals(s.TableName, request.TableName, StringComparison.Ordinal))
                .OrderBy(s => s.Arn, StringComparer.Ordinal)
                .ToList();
            if (request.ExclusiveStartStreamArn is { } start)
            {
                streams = streams.Where(s => string.CompareOrdinal(s.Arn, start) > 0).ToList();
            }

            var limit = request.Limit ?? 100;
            var page = streams.Take(limit).ToList();
            _cloud.RecordOperation(AwsServiceName.DynamoDb, "ListStreams");
            return new ListStreamsResponse
            {
                Streams = page.Select(s => new Stream { StreamArn = s.Arn, TableName = s.TableName, StreamLabel = s.Label }).ToList(),
                LastEvaluatedStreamArn = streams.Count > limit ? page[^1].Arn : null,
            };
        }
    }

    public DescribeStreamResponse DescribeStream(DescribeStreamRequest request)
    {
        lock (Store.Gate)
        {
            TrimmedStore();
            Require("DescribeStream", request.StreamArn);
            var stream = FindStream(request.StreamArn);
            var enabling = stream.EnablingUntil is { } enablingUntil && _cloud.TimeProvider.GetUtcNow() < enablingUntil;
            var shards = new List<Shard>();
            if (!enabling && (request.ExclusiveStartShardId is null || string.CompareOrdinal(stream.ShardId, request.ExclusiveStartShardId) > 0))
            {
                shards.Add(new Shard
                {
                    ShardId = stream.ShardId,
                    SequenceNumberRange = new SequenceNumberRange
                    {
                        StartingSequenceNumber = stream.StartingSequenceNumber,
                        EndingSequenceNumber = stream.EndingSequenceNumber,
                    },
                });
            }

            var keySchema = new List<KeySchemaElement> { new() { AttributeName = stream.KeySchema.Partition.Name, KeyType = "HASH" } };
            if (stream.KeySchema.Sort is not null)
            {
                keySchema.Add(new KeySchemaElement { AttributeName = stream.KeySchema.Sort.Name, KeyType = "RANGE" });
            }

            _cloud.RecordOperation(AwsServiceName.DynamoDb, "DescribeStream", stream.Arn);
            return new DescribeStreamResponse
            {
                StreamDescription = new StreamDescription
                {
                    StreamArn = stream.Arn,
                    StreamLabel = stream.Label,
                    StreamStatus = !stream.Enabled ? "DISABLED" : enabling ? "ENABLING" : "ENABLED",
                    StreamViewType = stream.ViewType,
                    CreationRequestDateTime = stream.CreatedAt.UtcDateTime,
                    TableName = stream.TableName,
                    KeySchema = keySchema,
                    Shards = shards,
                },
            };
        }
    }

    public GetShardIteratorResponse GetShardIterator(GetShardIteratorRequest request)
    {
        lock (Store.Gate)
        {
            Require("GetShardIterator", request.StreamArn);

            // GetShardIterator words a missing stream without naming it.
            var stream = request.StreamArn is not null && TrimmedStore().Streams.TryGetValue(request.StreamArn, out var found)
                ? found
                : throw DynamoDbErrors.ResourceNotFound("Requested resource not found: Stream does not exist");
            if (!string.Equals(request.ShardId, stream.ShardId, StringComparison.Ordinal))
            {
                throw DynamoDbErrors.ResourceNotFound($"Requested resource not found: Shard does not exist");
            }

            if (request.ShardIteratorType is "TRIM_HORIZON" or "LATEST" && request.SequenceNumber is not null)
            {
                throw DynamoDbErrors.InvalidParameter("SequenceNumber should not be passed for this iterator type");
            }

            int position;
            switch (request.ShardIteratorType)
            {
                case "AT_TIMESTAMP":
                {
                    var timestamp = request.Timestamp
                        ?? throw DynamoDbErrors.InvalidParameter("Valid timestamp must be provided when the iterator type is AT_TIMESTAMP");
                    position = stream.PositionAt(new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)));
                    break;
                }

                case "TRIM_HORIZON":
                    position = stream.FirstPosition;
                    break;
                case "LATEST":
                    position = stream.EndPosition;
                    break;
                case "AT_SEQUENCE_NUMBER" or "AFTER_SEQUENCE_NUMBER":
                {
                    var sequence = request.SequenceNumber ?? throw DynamoDbErrors.InvalidParameter("SequenceNumber cannot be null");
                    position = stream.PositionFrom(sequence, after: request.ShardIteratorType == "AFTER_SEQUENCE_NUMBER")
                        ?? throw DynamoDbErrors.Validation("Invalid SequenceNumber for the shard");
                    break;
                }

                default:
                    throw DynamoDbErrors.Validation($"Invalid ShardIteratorType: {request.ShardIteratorType}");
            }

            _cloud.RecordOperation(AwsServiceName.DynamoDb, "GetShardIterator", stream.Arn);
            return new GetShardIteratorResponse { ShardIterator = Iterator(stream, position) };
        }
    }

    /// <summary>
    /// The leading <paramref name="records"/> whose sizes total at most 1 MB, as one GetRecords page
    /// holds; a page always holds its first record.
    /// </summary>
    private static List<DynamoStreamRecord> WithinPageSize(List<DynamoStreamRecord> records)
    {
        const long PageBytes = 1024 * 1024;
        var total = 0L;
        var count = 0;
        while (count < records.Count && (count == 0 || total + records[count].SizeBytes <= PageBytes))
        {
            total += records[count].SizeBytes;
            count++;
        }

        return count == records.Count ? records : records.GetRange(0, count);
    }

    private string Iterator(DynamoStream stream, int position)
    {
        var issued = _cloud.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var text = string.Join("|", stream.Arn, stream.ShardId, position.ToString(CultureInfo.InvariantCulture), issued.ToString(CultureInfo.InvariantCulture));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    }

    public GetRecordsResponse GetRecords(GetRecordsRequest request)
    {
        string[] parts;
        try
        {
            parts = Encoding.UTF8.GetString(Convert.FromBase64String(request.ShardIterator ?? string.Empty)).Split('|');
        }
        catch (FormatException)
        {
            parts = [];
        }

        if (parts.Length != 4
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var position)
            || !long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var issued))
        {
            throw DynamoDbErrors.Validation("Invalid ShardIterator");
        }

        if (request.Limit is { } requested && (requested < 1 || requested > 1000))
        {
            throw DynamoDbErrors.ValidationClause(AwsValidation.Clause(requested.ToString(CultureInfo.InvariantCulture), "limit", requested < 1 ? "Member must have value greater than or equal to 1" : "Member must have value less than or equal to 1000"));
        }

        lock (Store.Gate)
        {
            TrimmedStore();
            Require("GetRecords", parts[0]);
            var stream = FindStream(parts[0]);
            if (_cloud.TimeProvider.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(issued) > IteratorLifetime)
            {
                throw new DynamoDbException("ExpiredIteratorException", "Iterator expired. The iterator was created more than 15 minutes ago.");
            }

            if (position < stream.FirstPosition)
            {
                throw new DynamoDbException("TrimmedDataAccessException", "The operation attempted to read past the oldest stream record in a shard.");
            }

            var limit = request.Limit ?? 1000;
            var records = WithinPageSize(stream.From(position, limit));
            var next = position + records.Count;
            _cloud.RecordOperation(AwsServiceName.DynamoDb, "GetRecords", stream.Arn);
            return new GetRecordsResponse
            {
                Records = records.Select(r => ToRecord(stream, r)).ToList(),
                NextShardIterator = !stream.Enabled && next >= stream.EndPosition ? null : Iterator(stream, next),
            };
        }
    }

    private static Record ToRecord(DynamoStream stream, DynamoStreamRecord record) => new()
    {
        EventID = record.EventId,
        EventName = record.EventName,
        EventVersion = "1.1",
        EventSource = "aws:dynamodb",
        AwsRegion = stream.Region,
        Dynamodb = new StreamRecord
        {
            ApproximateCreationDateTime = DateTimeOffset.FromUnixTimeSeconds(record.CreatedAt.ToUnixTimeSeconds()).UtcDateTime,
            Keys = record.Keys,
            NewImage = record.NewImage as Dictionary<string, DynamoValue>,
            OldImage = record.OldImage as Dictionary<string, DynamoValue>,
            SequenceNumber = record.SequenceNumber,
            SizeBytes = record.SizeBytes,
            StreamViewType = stream.ViewType,
        },
        UserIdentity = record.ByTimeToLive ? new Identity { PrincipalId = "dynamodb.amazonaws.com", Type = "Service" } : null,
    };
}
