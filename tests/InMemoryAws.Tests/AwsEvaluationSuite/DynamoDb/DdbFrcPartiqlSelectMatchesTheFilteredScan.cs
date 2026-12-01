// Translated from behavioral/dynamodb/check_ddb_frc_partiql_select_matches_the_filtered_scan.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-partiql-select-matches-the-filtered-scan</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcPartiqlSelectMatchesTheFilteredScan
{
    private const string Check = "ddb-frc-partiql-select-matches-the-filtered-scan";

    /// <summary>
    /// ExecuteStatement, with the predicate given inline and as bound parameters, returns the same
    /// item ids as the equivalent Scan's FilterExpression -- including an empty string literal, which
    /// PartiQL must parse as an empty string, not NULL.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-partiql-select-matches-the-filtered-scan")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "pq");
        await Seed(ctx, name);

        async Task<List<string>> RunStmt(string stmt, List<AttributeValue>? parameters = null)
        {
            var ids = new List<string>();
            string? token = null;
            while (true)
            {
                var request = new ExecuteStatementRequest { Statement = stmt, ConsistentRead = true };
                if (parameters is not null)
                {
                    request.Parameters = parameters;
                }

                if (token is not null)
                {
                    request.NextToken = token;
                }

                var page = await ddb.ExecuteStatementAsync(request);
                ids.AddRange(page.Items.Select(i => i["id"].S));
                token = page.NextToken;
                if (string.IsNullOrEmpty(token))
                {
                    return [.. ids.Order(StringComparer.Ordinal)];
                }
            }
        }

        var literal = await RunStmt($"SELECT id FROM \"{name}\" WHERE tag = '' AND ResolvedAt > 0");
        var param = await RunStmt($"SELECT id FROM \"{name}\" WHERE tag = ? AND ResolvedAt > ?", [S(""), N("0")]);
        var scan = Ids((await ScanFiltered(ddb, name)).Items);
        Ensure(literal.SequenceEqual(Match), $"PartiQL with literals returned {TupleRepr(literal)}, expected {TupleRepr(Match)}");
        Ensure(param.SequenceEqual(Match), $"PartiQL with parameters returned {TupleRepr(param)}, expected {TupleRepr(Match)}");
        Ensure(scan.SequenceEqual(literal), $"Scan returned {TupleRepr(scan)} where PartiQL returned {TupleRepr(literal)}");
    }
}
