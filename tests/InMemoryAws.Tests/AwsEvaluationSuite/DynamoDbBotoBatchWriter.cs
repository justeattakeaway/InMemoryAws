using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// boto3's <c>BatchWriter(table, ddb, flush_amount=..., overwrite_by_pkeys=...)</c>: requests buffer
/// up, a request replaces a buffered one with the same values of <c>overwrite_by_pkeys</c>, each full
/// buffer goes as one BatchWriteItem, and unprocessed items rejoin the buffer.
/// </summary>
public sealed class DynamoDbBotoBatchWriter
{
    private readonly IAmazonDynamoDB _ddb;
    private readonly string _table;
    private readonly int _flushAmount;
    private readonly string[]? _overwriteByPkeys;
    private readonly List<WriteRequest> _buffer = [];

    private DynamoDbBotoBatchWriter(IAmazonDynamoDB ddb, string table, int flushAmount, string[]? overwriteByPkeys)
    {
        _ddb = ddb;
        _table = table;
        _flushAmount = flushAmount;
        _overwriteByPkeys = overwriteByPkeys;
    }

    /// <summary><c>with BatchWriter(...) as writer:</c>: leaving the block, by an exception too, flushes what is still buffered.</summary>
    public static async Task Use(
        IAmazonDynamoDB ddb, string table, Func<DynamoDbBotoBatchWriter, Task> body, int flushAmount = 25, string[]? overwriteByPkeys = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(body);
        var writer = new DynamoDbBotoBatchWriter(ddb, table, flushAmount, overwriteByPkeys);
        try
        {
            await body(writer);
        }
        finally
        {
            while (writer._buffer.Count > 0)
            {
                await writer.Flush();
            }
        }
    }

    public Task PutItem(Dictionary<string, AttributeValue> item) =>
        Add(new WriteRequest { PutRequest = new PutRequest { Item = item } });

    public Task DeleteItem(Dictionary<string, AttributeValue> key) =>
        Add(new WriteRequest { DeleteRequest = new DeleteRequest { Key = key } });

    private async Task Add(WriteRequest request)
    {
        if (_overwriteByPkeys is not null)
        {
            var values = PkeyValues(request);
            _buffer.RemoveAll(buffered => Py.Equal(PkeyValues(buffered), values));
        }

        _buffer.Add(request);
        if (_buffer.Count >= _flushAmount)
        {
            await Flush();
        }
    }

    private async Task Flush()
    {
        var send = _buffer.Take(_flushAmount).ToList();
        _buffer.RemoveRange(0, send.Count);
        var response = await _ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new() { [_table] = send } });
        if (response.UnprocessedItems?.GetValueOrDefault(_table) is { } unprocessed)
        {
            _buffer.AddRange(unprocessed);
        }
    }

    private List<AttributeValue> PkeyValues(WriteRequest request)
    {
        var members = request.PutRequest?.Item ?? request.DeleteRequest.Key;
        return [.. _overwriteByPkeys!.Select(name => members[name])];
    }
}
