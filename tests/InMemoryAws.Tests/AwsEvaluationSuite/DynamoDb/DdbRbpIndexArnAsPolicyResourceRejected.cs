// Translated from behavioral/dynamodb/check_ddb_rbp_index_arn_as_policy_resource_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-index-arn-as-policy-resource-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpIndexArnAsPolicyResourceRejected
{
    private const string Check = "ddb-rbp-index-arn-as-policy-resource-rejected";

    /// <summary>
    /// A GSI's ARN is not a policy-bearing resource: GetResourcePolicy and PutResourcePolicy both
    /// refuse it with the exact ValidationException real AWS returns, even on an index live on a
    /// table that itself accepts policies — pinning the refusal to the resource TYPE.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-index-arn-as-policy-resource-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-idx-"), extra: r =>
        {
            r.AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S), new AttributeDefinition("g", ScalarAttributeType.S)];
            r.GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = "byG",
                    KeySchema = [new KeySchemaElement("g", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ];
        });
        var arn = table.TableArn;
        var indexArn = table.GlobalSecondaryIndexes[0].IndexArn;
        Ensure(indexArn == $"{arn}/index/byG", $"the GSI's ARN is {Py.Repr(indexArn)}");

        var expectedArnMsg =
            "One or more parameter values were invalid: Invalid resource arn provided, only table " +
            $"or stream is accepted. Provided resource arn: {indexArn}";
        var got = await Refusal(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = indexArn }));
        Ensure(
            got == ("ValidationException", expectedArnMsg),
            $"GetResourcePolicy on an index ARN answered {ErrorRepr(got)}, expected " +
            $"('ValidationException', {Py.Repr(expectedArnMsg)})");
        var put = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = indexArn,
            Policy = Dumps(Doc(ctx, indexArn, ["dynamodb:Query"])),
        }));
        Ensure(
            put == ("ValidationException", expectedArnMsg),
            $"PutResourcePolicy on an index ARN answered {ErrorRepr(put)}, expected " +
            $"('ValidationException', {Py.Repr(expectedArnMsg)})");
        var expectedNotFound = $"Resource-based policy not found for the provided ResourceArn: {arn}";
        var notFound = await GetPolicyOrCode(ddb, arn);
        Ensure(
            notFound.Error == ("PolicyNotFoundException", expectedNotFound),
            $"the refused index put attached a policy to the parent table, GET answered {notFound.ReprWithMessage()}, " +
            $"expected ('PolicyNotFoundException', {Py.Repr(expectedNotFound)})");
        var ctl = Doc(ctx, arn, ["dynamodb:Query"]);
        await PutPolicy(ddb, arn, ctl);
        var served = await GetPolicyOrCode(ddb, arn);
        Ensure(
            served.IsPolicy && SameMeaning(served.Document, ctl),
            $"control: the parent table's own policy must be accepted and served, GET answered {served.ReprWithMessage()}");
    }
}
