// Translated from behavioral/dynamodb/check_describe_import_arn_outside_length_bounds_rejected_as_invalid.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-import-arn-outside-length-bounds-rejected-as-invalid</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeImportArnOutsideLengthBoundsRejectedAsInvalid
{
    private static readonly (string Code, string Message) Invalid = ("ValidationException", "Invalid Import ARN");

    /// <summary>
    /// DescribeImport answers a well-formed ARN of a missing import with ImportNotFoundException, and
    /// refuses a 36-character or a 1025-character ImportArn as an invalid import ARN, not by length.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-import-arn-outside-length-bounds-rejected-as-invalid")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-imparn-");
        var head = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}/import/";

        Task<(string? Code, string? Message)> Refusal(Amazon.DynamoDBv2.IAmazonDynamoDB client, string arn) =>
            DynamoDbTableChecks.RefusalOf(
                () => client.DescribeImportAsync(new DescribeImportRequest { ImportArn = arn }),
                result => $"expected DescribeImport to be refused, but it answered {result}");

        var missing = head + "01700000000000-a1b2c3d4";
        var got = await Refusal(ddb, missing);
        Ensure(got == ("ImportNotFoundException", $"Import not found: Import with arn: {missing} doesn't exist"),
            $"a well-formed ARN of an import that never ran was answered {Py.Repr(got)}");

        var tooLong = head + new string('0', 1025 - head.Length);
        Ensure(tooLong.Length == 1025, $"built an ARN of {tooLong.Length} characters");
        got = await Refusal(ddb, tooLong);
        Ensure(got == Invalid, $"a 1025-character import ARN was answered {Py.Repr(got)}");

        var tooShort = "arn:aws:dynamodb:" + new string('9', 19);
        Ensure(tooShort.Length == 36, $"built a value of {tooShort.Length} characters");
        // The SDK refuses a value under the modeled minimum before sending it; send it as written.
        var unvalidated = ctx.Dynamo;
        got = await Refusal(unvalidated, tooShort);
        Ensure(got == Invalid, $"a 36-character import ARN was answered {Py.Repr(got)}");
    }
}
