using InMemoryAws.DynamoDb.Model;

namespace InMemoryAws.DynamoDb;

/// <summary>
/// Operations for features that need services or infrastructure the cloud doesn't emulate: S3
/// exports and imports, Kinesis destinations and bulk operations. Each answers
/// <c>UnknownOperationException</c>.
/// </summary>
internal sealed partial class InternalDynamoDbClient
{
    public CancelBulkOperationResponse CancelBulkOperation(CancelBulkOperationRequest request)
        => throw new NotSupportedException("CancelBulkOperation is not supported by the in-memory DynamoDB.");

    public DescribeBulkOperationResponse DescribeBulkOperation(DescribeBulkOperationRequest request)
        => throw new NotSupportedException("DescribeBulkOperation is not supported by the in-memory DynamoDB.");

    public KinesisStreamingDestinationOutput DisableKinesisStreamingDestination(KinesisStreamingDestinationInput request)
        => throw new NotSupportedException("DisableKinesisStreamingDestination is not supported by the in-memory DynamoDB.");

    public KinesisStreamingDestinationOutput EnableKinesisStreamingDestination(KinesisStreamingDestinationInput request)
        => throw new NotSupportedException("EnableKinesisStreamingDestination is not supported by the in-memory DynamoDB.");

    public ExportTableToPointInTimeResponse ExportTableToPointInTime(ExportTableToPointInTimeRequest request)
        => throw new NotSupportedException("ExportTableToPointInTime is not supported by the in-memory DynamoDB.");

    public ImportTableResponse ImportTable(ImportTableRequest request)
        => throw new NotSupportedException("ImportTable is not supported by the in-memory DynamoDB.");

    public ListBulkOperationsResponse ListBulkOperations(ListBulkOperationsRequest request)
        => throw new NotSupportedException("ListBulkOperations is not supported by the in-memory DynamoDB.");

    public StartBulkPutItemsResponse StartBulkPutItems(StartBulkPutItemsRequest request)
        => throw new NotSupportedException("StartBulkPutItems is not supported by the in-memory DynamoDB.");

    public UpdateKinesisStreamingDestinationResponse UpdateKinesisStreamingDestination(UpdateKinesisStreamingDestinationRequest request)
        => throw new NotSupportedException("UpdateKinesisStreamingDestination is not supported by the in-memory DynamoDB.");

}
