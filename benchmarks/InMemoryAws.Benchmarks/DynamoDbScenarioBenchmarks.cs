using System.Net.Http.Headers;
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using BenchmarkDotNet.Attributes;
using InMemoryAws.Http;

namespace InMemoryAws.Benchmarks;

/// <summary>
/// DynamoDB workload benchmarks covering common operations (GetItem, PutItem, UpdateItem, Query,
/// Scan, BatchGetItem, BatchWriteItem, TransactGetItems, TransactWriteItems) and creating a cloud
/// and table.
/// <para>
/// Each scenario is benchmarked both directly against <see cref="InMemoryAwsHttpMessageHandler"/>
/// (<c>Raw_*</c>, isolating InMemoryAws without AWS SDK overhead and matching how consumers like
/// EfficientDynamoDb call the handler) and through <see cref="AmazonDynamoDBClient"/> (<c>Sdk_*</c>).
/// </para>
/// </summary>
[MemoryDiagnoser]
public class DynamoDbScenarioBenchmarks
{
    private const string TableName = "ddb_bench";
    private const string ScanTableName = "ddb_bench_scan";
    private const int BatchSize = 20;
    private const int QueryItemCount = 20;
    private const int ScanItemCount = 100;

    private static readonly MediaTypeHeaderValue DynamoJsonMediaType = new("application/x-amz-json-1.0");

    private InMemoryAwsCloud _cloud = null!;
    private AmazonDynamoDBClient _sdk = null!;
    private HttpClient _raw = null!;
    private Uri _serviceUri = null!;

    private byte[] _rawCreateTableBody = null!;
    private byte[] _rawGetItemBody = null!;
    private byte[] _rawPutItemBody = null!;
    private byte[] _rawUpdateItemBody = null!;
    private byte[] _rawQueryBody = null!;
    private byte[] _rawScanBody = null!;
    private byte[] _rawBatchGetBody = null!;
    private byte[] _rawBatchWriteBody = null!;
    private byte[] _rawTransactGetBody = null!;
    private byte[] _rawTransactWriteBody = null!;

    [GlobalSetup]
    public async Task SetupAsync()
    {
        _cloud = new InMemoryAwsCloud { CurrentRegion = "us-east-1" };
        _sdk = _cloud.CreateDynamoDbClient();
        _serviceUri = AwsServiceEndpoints.GetServiceUrl(_cloud, AwsServiceType.DynamoDb);
        _raw = new HttpClient(new InMemoryAwsHttpMessageHandler(_cloud, AwsServiceType.DynamoDb), disposeHandler: true)
        {
            BaseAddress = _serviceUri,
        };

        await CreateBenchTableAsync(_sdk, TableName);
        await CreateBenchTableAsync(_sdk, ScanTableName);

        // Seed items for Get, Update, Query, BatchGet, TransactGet, TransactWrite.
        for (var i = 0; i < QueryItemCount; i++)
        {
            await _sdk.PutItemAsync(TableName, MakeItem("pk-main", $"sk-{i:D4}", i));
        }

        // Seed items for Scan (100 items across 10 partitions, 20% active).
        for (var i = 0; i < ScanItemCount; i++)
        {
            await _sdk.PutItemAsync(ScanTableName, MakeItem($"scan-pk-{i % 10}", $"sk-{i:D4}", i, active: i % 5 == 0));
        }

        _rawCreateTableBody = Encoding.UTF8.GetBytes("""
            {
              "TableName": "ddb_test",
              "AttributeDefinitions": [
                { "AttributeName": "pk", "AttributeType": "S" },
                { "AttributeName": "sk", "AttributeType": "S" }
              ],
              "KeySchema": [
                { "AttributeName": "pk", "KeyType": "HASH" },
                { "AttributeName": "sk", "KeyType": "RANGE" }
              ],
              "BillingMode": "PAY_PER_REQUEST"
            }
            """);

        _rawGetItemBody = Encoding.UTF8.GetBytes($$$$"""
            {"TableName":"{{{{TableName}}}}","Key":{"pk":{"S":"pk-main"},"sk":{"S":"sk-0005"}}}
            """);

        _rawPutItemBody = Encoding.UTF8.GetBytes($$"""
            {
              "TableName": "{{TableName}}",
              "Item": {
                "pk": { "S": "pk-put" },
                "sk": { "S": "sk-0001" },
                "name": { "S": "Order #12345" },
                "count": { "N": "42" },
                "price": { "N": "19.95" },
                "active": { "BOOL": true },
                "tags": { "L": [{ "S": "fast" }, { "S": "dynamo" }, { "N": "100" }] },
                "meta": { "M": { "region": { "S": "us-east-1" }, "version": { "N": "3" } } }
              },
              "ConditionExpression": "attribute_not_exists(missingAttr)"
            }
            """);

        _rawUpdateItemBody = Encoding.UTF8.GetBytes($$"""
            {
              "TableName": "{{TableName}}",
              "Key": { "pk": { "S": "pk-main" }, "sk": { "S": "sk-0001" } },
              "UpdateExpression": "SET #n = :name, #c = #c + :inc",
              "ConditionExpression": "attribute_exists(pk)",
              "ExpressionAttributeNames": { "#n": "name", "#c": "count" },
              "ExpressionAttributeValues": { ":name": { "S": "Updated Order" }, ":inc": { "N": "1" } },
              "ReturnValues": "ALL_NEW"
            }
            """);

        _rawQueryBody = Encoding.UTF8.GetBytes($$"""
            {
              "TableName": "{{TableName}}",
              "KeyConditionExpression": "pk = :pk AND sk BETWEEN :lo AND :hi",
              "FilterExpression": "#c >= :minCount",
              "ProjectionExpression": "pk, sk, #n, #c, meta",
              "ExpressionAttributeNames": { "#n": "name", "#c": "count" },
              "ExpressionAttributeValues": {
                ":pk": { "S": "pk-main" },
                ":lo": { "S": "sk-0000" },
                ":hi": { "S": "sk-0019" },
                ":minCount": { "N": "0" }
              }
            }
            """);

        _rawScanBody = Encoding.UTF8.GetBytes($$"""
            {
              "TableName": "{{ScanTableName}}",
              "FilterExpression": "active = :active",
              "ExpressionAttributeValues": { ":active": { "BOOL": true } }
            }
            """);

        _rawBatchGetBody = BuildRawBatchGetBody();
        _rawBatchWriteBody = BuildRawBatchWriteBody();
        _rawTransactGetBody = BuildRawTransactGetBody();
        _rawTransactWriteBody = BuildRawTransactWriteBody();

        // Smoke-check every benchmark once before timing.
        await Raw_CreateCloudAndTable();
        await Raw_GetItem();
        await Raw_PutItem();
        await Raw_UpdateItem();
        await Raw_Query();
        await Raw_Scan();
        await Raw_BatchGetItem();
        await Raw_BatchWriteItem();
        await Raw_TransactGetItems();
        await Raw_TransactWriteItems();

        await Sdk_CreateCloudAndTable();
        await Sdk_GetItem();
        await Sdk_PutItem();
        await Sdk_UpdateItem();
        await Sdk_Query();
        await Sdk_Scan();
        await Sdk_BatchGetItem();
        await Sdk_BatchWriteItem();
        await Sdk_TransactGetItems();
        await Sdk_TransactWriteItems();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _sdk.Dispose();
        _raw.Dispose();
    }

    // ------------------------------------------------------------------
    // Raw handler benchmarks (InMemoryAws only, no AWS SDK overhead)
    // ------------------------------------------------------------------

    [Benchmark]
    public async Task Raw_CreateCloudAndTable()
    {
        var cloud = new InMemoryAwsCloud { CurrentRegion = "us-east-1" };
        using var client = new HttpClient(new InMemoryAwsHttpMessageHandler(cloud, AwsServiceType.DynamoDb), disposeHandler: true);
        var url = AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.DynamoDb);
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new ByteArrayContent(_rawCreateTableBody),
        };
        request.Content.Headers.ContentType = DynamoJsonMediaType;
        request.Headers.TryAddWithoutValidation("X-Amz-Target", "DynamoDB_20120810.CreateTable");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    [Benchmark]
    public Task Raw_GetItem() => SendRawAsync("DynamoDB_20120810.GetItem", _rawGetItemBody);

    [Benchmark]
    public Task Raw_PutItem() => SendRawAsync("DynamoDB_20120810.PutItem", _rawPutItemBody);

    [Benchmark]
    public Task Raw_UpdateItem() => SendRawAsync("DynamoDB_20120810.UpdateItem", _rawUpdateItemBody);

    [Benchmark]
    public Task Raw_Query() => SendRawAsync("DynamoDB_20120810.Query", _rawQueryBody);

    [Benchmark]
    public Task Raw_Scan() => SendRawAsync("DynamoDB_20120810.Scan", _rawScanBody);

    [Benchmark]
    public Task Raw_BatchGetItem() => SendRawAsync("DynamoDB_20120810.BatchGetItem", _rawBatchGetBody);

    [Benchmark]
    public Task Raw_BatchWriteItem() => SendRawAsync("DynamoDB_20120810.BatchWriteItem", _rawBatchWriteBody);

    [Benchmark]
    public Task Raw_TransactGetItems() => SendRawAsync("DynamoDB_20120810.TransactGetItems", _rawTransactGetBody);

    [Benchmark]
    public Task Raw_TransactWriteItems() => SendRawAsync("DynamoDB_20120810.TransactWriteItems", _rawTransactWriteBody);

    // ------------------------------------------------------------------
    // AWS SDK benchmarks (end-to-end through AmazonDynamoDBClient)
    // ------------------------------------------------------------------

    [Benchmark]
    public async Task Sdk_CreateCloudAndTable()
    {
        var cloud = new InMemoryAwsCloud { CurrentRegion = "us-east-1" };
        using var client = cloud.CreateDynamoDbClient();
        await CreateBenchTableAsync(client, "ddb_test");
    }

    [Benchmark]
    public Task Sdk_GetItem() => _sdk.GetItemAsync(TableName, new Dictionary<string, AttributeValue>
    {
        ["pk"] = new() { S = "pk-main" },
        ["sk"] = new() { S = "sk-0005" },
    });

    [Benchmark]
    public Task Sdk_PutItem() => _sdk.PutItemAsync(new PutItemRequest
    {
        TableName = TableName,
        Item = MakeItem("pk-put", "sk-0001", 42),
        ConditionExpression = "attribute_not_exists(missingAttr)",
    });

    [Benchmark]
    public Task Sdk_UpdateItem() => _sdk.UpdateItemAsync(new UpdateItemRequest
    {
        TableName = TableName,
        Key = new Dictionary<string, AttributeValue>
        {
            ["pk"] = new() { S = "pk-main" },
            ["sk"] = new() { S = "sk-0001" },
        },
        UpdateExpression = "SET #n = :name, #c = #c + :inc",
        ConditionExpression = "attribute_exists(pk)",
        ExpressionAttributeNames = new Dictionary<string, string> { ["#n"] = "name", ["#c"] = "count" },
        ExpressionAttributeValues = new Dictionary<string, AttributeValue>
        {
            [":name"] = new() { S = "Updated Order" },
            [":inc"] = new() { N = "1" },
        },
        ReturnValues = ReturnValue.ALL_NEW,
    });

    [Benchmark]
    public Task Sdk_Query() => _sdk.QueryAsync(new QueryRequest
    {
        TableName = TableName,
        KeyConditionExpression = "pk = :pk AND sk BETWEEN :lo AND :hi",
        FilterExpression = "#c >= :minCount",
        ProjectionExpression = "pk, sk, #n, #c, meta",
        ExpressionAttributeNames = new Dictionary<string, string> { ["#n"] = "name", ["#c"] = "count" },
        ExpressionAttributeValues = new Dictionary<string, AttributeValue>
        {
            [":pk"] = new() { S = "pk-main" },
            [":lo"] = new() { S = "sk-0000" },
            [":hi"] = new() { S = "sk-0019" },
            [":minCount"] = new() { N = "0" },
        },
    });

    [Benchmark]
    public Task Sdk_Scan() => _sdk.ScanAsync(new ScanRequest
    {
        TableName = ScanTableName,
        FilterExpression = "active = :active",
        ExpressionAttributeValues = new Dictionary<string, AttributeValue>
        {
            [":active"] = new() { BOOL = true },
        },
    });

    [Benchmark]
    public Task Sdk_BatchGetItem()
    {
        var keys = new List<Dictionary<string, AttributeValue>>(BatchSize);
        for (var i = 0; i < BatchSize; i++)
        {
            keys.Add(new Dictionary<string, AttributeValue>
            {
                ["pk"] = new() { S = "pk-main" },
                ["sk"] = new() { S = $"sk-{i:D4}" },
            });
        }

        return _sdk.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new Dictionary<string, KeysAndAttributes>
            {
                [TableName] = new() { Keys = keys },
            },
        });
    }

    [Benchmark]
    public Task Sdk_BatchWriteItem()
    {
        var writes = new List<WriteRequest>(BatchSize);
        for (var i = 0; i < BatchSize; i++)
        {
            writes.Add(new WriteRequest { PutRequest = new PutRequest { Item = MakeItem("pk-batch", $"sk-{i:D4}", i) } });
        }

        return _sdk.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new Dictionary<string, List<WriteRequest>>
            {
                [TableName] = writes,
            },
        });
    }

    [Benchmark]
    public Task Sdk_TransactGetItems()
    {
        var items = new List<TransactGetItem>(5);
        for (var i = 0; i < 5; i++)
        {
            items.Add(new TransactGetItem
            {
                Get = new Get
                {
                    TableName = TableName,
                    Key = new Dictionary<string, AttributeValue>
                    {
                        ["pk"] = new() { S = "pk-main" },
                        ["sk"] = new() { S = $"sk-{i:D4}" },
                    },
                },
            });
        }

        return _sdk.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = items });
    }

    [Benchmark]
    public Task Sdk_TransactWriteItems() => _sdk.TransactWriteItemsAsync(new TransactWriteItemsRequest
    {
        TransactItems =
        [
            new TransactWriteItem { Put = new Put { TableName = TableName, Item = MakeItem("pk-tx", "sk-0001", 1) } },
            new TransactWriteItem { Put = new Put { TableName = TableName, Item = MakeItem("pk-tx", "sk-0002", 2) } },
            new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = TableName,
                    Key = new Dictionary<string, AttributeValue> { ["pk"] = new() { S = "pk-main" }, ["sk"] = new() { S = "sk-0002" } },
                    UpdateExpression = "SET #c = #c + :inc",
                    ExpressionAttributeNames = new Dictionary<string, string> { ["#c"] = "count" },
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":inc"] = new() { N = "1" } },
                },
            },
            new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = TableName,
                    Key = new Dictionary<string, AttributeValue> { ["pk"] = new() { S = "pk-main" }, ["sk"] = new() { S = "sk-0003" } },
                    UpdateExpression = "SET #c = #c + :inc",
                    ExpressionAttributeNames = new Dictionary<string, string> { ["#c"] = "count" },
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":inc"] = new() { N = "1" } },
                },
            },
            new TransactWriteItem
            {
                ConditionCheck = new ConditionCheck
                {
                    TableName = TableName,
                    Key = new Dictionary<string, AttributeValue> { ["pk"] = new() { S = "pk-main" }, ["sk"] = new() { S = "sk-0004" } },
                    ConditionExpression = "attribute_exists(pk)",
                },
            },
        ],
    });

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private async Task SendRawAsync(string target, byte[] body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _serviceUri)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = DynamoJsonMediaType;
        request.Headers.TryAddWithoutValidation("X-Amz-Target", target);
        using var response = await _raw.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private static Task<CreateTableResponse> CreateBenchTableAsync(AmazonDynamoDBClient client, string tableName) =>
        client.CreateTableAsync(new CreateTableRequest
        {
            TableName = tableName,
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("sk", ScalarAttributeType.S),
            ],
            KeySchema =
            [
                new KeySchemaElement("pk", KeyType.HASH),
                new KeySchemaElement("sk", KeyType.RANGE),
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        });

    private static Dictionary<string, AttributeValue> MakeItem(string pk, string sk, int index, bool active = true) => new()
    {
        ["pk"] = new() { S = pk },
        ["sk"] = new() { S = sk },
        ["name"] = new() { S = $"Order #{index}" },
        ["count"] = new() { N = index.ToString(CultureInfo.InvariantCulture) },
        ["price"] = new() { N = "19.95" },
        ["active"] = new() { BOOL = active },
        ["tags"] = new() { L = [new() { S = "fast" }, new() { S = "dynamo" }, new() { N = "100" }] },
        ["meta"] = new()
        {
            M = new Dictionary<string, AttributeValue>
            {
                ["region"] = new() { S = "us-east-1" },
                ["version"] = new() { N = "3" },
            },
        },
    };

    private static byte[] BuildRawBatchGetBody()
    {
        var keys = new StringBuilder();
        for (var i = 0; i < BatchSize; i++)
        {
            if (i > 0)
            {
                keys.Append(',');
            }

            keys.Append(CultureInfo.InvariantCulture, $$$"""{"pk":{"S":"pk-main"},"sk":{"S":"sk-{{{i:D4}}}"}}""");
        }

        return Encoding.UTF8.GetBytes($$$$"""{"RequestItems":{"{{{{TableName}}}}":{"Keys":[{{{{keys}}}}]}}}""");
    }

    private static byte[] BuildRawBatchWriteBody()
    {
        var writes = new StringBuilder();
        for (var i = 0; i < BatchSize; i++)
        {
            if (i > 0)
            {
                writes.Append(',');
            }

            writes.Append(CultureInfo.InvariantCulture, $$$$$$$"""{"PutRequest":{"Item":{"pk":{"S":"pk-batch"},"sk":{"S":"sk-{{{{{{{i:D4}}}}}}}"},"name":{"S":"Order #{{{{{{{i}}}}}}}"},"count":{"N":"{{{{{{{i}}}}}}}"},"price":{"N":"19.95"},"active":{"BOOL":true},"tags":{"L":[{"S":"fast"},{"S":"dynamo"},{"N":"100"}]},"meta":{"M":{"region":{"S":"us-east-1"},"version":{"N":"3"}}}}}}""");
        }

        return Encoding.UTF8.GetBytes($$$"""{"RequestItems":{"{{{TableName}}}":[{{{writes}}}]}}""");
    }

    private static byte[] BuildRawTransactGetBody()
    {
        var items = new StringBuilder();
        for (var i = 0; i < 5; i++)
        {
            if (i > 0)
            {
                items.Append(',');
            }

            items.Append(CultureInfo.InvariantCulture, $$$$$"""{"Get":{"TableName":"{{{{{TableName}}}}}","Key":{"pk":{"S":"pk-main"},"sk":{"S":"sk-{{{{{i:D4}}}}}"}}}}""");
        }

        return Encoding.UTF8.GetBytes($$"""{"TransactItems":[{{items}}]}""");
    }

    private static byte[] BuildRawTransactWriteBody() => Encoding.UTF8.GetBytes($$$$$$$"""
        {
          "TransactItems": [
            {"Put":{"TableName":"{{{{{{{TableName}}}}}}}","Item":{"pk":{"S":"pk-tx"},"sk":{"S":"sk-0001"},"name":{"S":"Order #1"},"count":{"N":"1"},"price":{"N":"19.95"},"active":{"BOOL":true},"tags":{"L":[{"S":"fast"},{"S":"dynamo"},{"N":"100"}]},"meta":{"M":{"region":{"S":"us-east-1"},"version":{"N":"3"}}}}}},
            {"Put":{"TableName":"{{{{{{{TableName}}}}}}}","Item":{"pk":{"S":"pk-tx"},"sk":{"S":"sk-0002"},"name":{"S":"Order #2"},"count":{"N":"2"},"price":{"N":"19.95"},"active":{"BOOL":true},"tags":{"L":[{"S":"fast"},{"S":"dynamo"},{"N":"100"}]},"meta":{"M":{"region":{"S":"us-east-1"},"version":{"N":"3"}}}}}},
            {"Update":{"TableName":"{{{{{{{TableName}}}}}}}","Key":{"pk":{"S":"pk-main"},"sk":{"S":"sk-0002"}},"UpdateExpression":"SET #c = #c + :inc","ExpressionAttributeNames":{"#c":"count"},"ExpressionAttributeValues":{":inc":{"N":"1"}}}},
            {"Update":{"TableName":"{{{{{{{TableName}}}}}}}","Key":{"pk":{"S":"pk-main"},"sk":{"S":"sk-0003"}},"UpdateExpression":"SET #c = #c + :inc","ExpressionAttributeNames":{"#c":"count"},"ExpressionAttributeValues":{":inc":{"N":"1"}}}},
            {"ConditionCheck":{"TableName":"{{{{{{{TableName}}}}}}}","Key":{"pk":{"S":"pk-main"},"sk":{"S":"sk-0004"}},"ConditionExpression":"attribute_exists(pk)"}}
          ]
        }
        """);
}
