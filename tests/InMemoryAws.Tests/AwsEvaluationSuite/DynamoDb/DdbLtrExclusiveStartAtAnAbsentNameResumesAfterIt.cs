// Translated from behavioral/dynamodb/check_ddb_ltr_exclusive_start_at_an_absent_name_resumes_after_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-exclusive-start-at-an-absent-name-resumes-after-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrExclusiveStartAtAnAbsentNameResumesAfterIt
{
    private const string Check = "ddb-ltr-exclusive-start-at-an-absent-name-resumes-after-it";

    /// <summary>
    /// ExclusiveStartTableName is a name-order cursor: an absent name resumes strictly after it.
    /// A cursor `<tok>-a0` that names no table resumes at `<tok>-b`; an existing name is excluded.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-exclusive-start-at-an-absent-name-resumes-after-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tok = FidelityContext.UniqueName("sim2real-ddb-ltr-cur-");
        var (a, b) = ($"{tok}-a", $"{tok}-b");
        await Create(ctx, ddb, Check, a);
        await Create(ctx, ddb, Check, b);
        await Active(ddb, a);
        await Active(ddb, b);

        var absent = await ListedUnder(ddb, tok, exclusiveStart: $"{tok}-a0");
        Ensure(absent.SequenceEqual([b]), $"resuming after the absent name {tok}-a0 returned {Py.Repr(absent)}, expected [{Py.Repr(b)}]");

        var exact = await ListedUnder(ddb, tok, exclusiveStart: a);
        Ensure(exact.SequenceEqual([b]), $"resuming after the existing name {Py.Repr(a)} returned {Py.Repr(exact)}, expected [{Py.Repr(b)}]");

        var before = await ListedUnder(ddb, tok, exclusiveStart: tok);
        Ensure(
            before.SequenceEqual([a, b]),
            $"resuming after the bare prefix {Py.Repr(tok)} returned {Py.Repr(before)}, expected [{Py.Repr(a)}, {Py.Repr(b)}]");
    }
}
