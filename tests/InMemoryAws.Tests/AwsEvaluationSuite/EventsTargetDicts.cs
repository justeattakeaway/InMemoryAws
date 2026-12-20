using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Targets as boto3 dicts, for checks that compare what ListTargetsByRule returns with what
/// PutTargets sent: only the members that are set, under their wire names. Covers the members the
/// role-backed target checks use (Batch, Redshift Data, SageMaker pipeline and Run Command parameters).
/// </summary>
public static class EventsTargetDicts
{
    /// <summary>A target as boto3 shows it.</summary>
    public static JsonObject Dict(Target target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var d = new JsonObject();
        Put(d, "Id", target.Id);
        Put(d, "Arn", target.Arn);
        Put(d, "RoleArn", target.RoleArn);
        Put(d, "Input", target.Input);
        Put(d, "InputPath", target.InputPath);
        if (target.BatchParameters is { } batch)
        {
            var b = new JsonObject();
            Put(b, "JobDefinition", batch.JobDefinition);
            Put(b, "JobName", batch.JobName);
            if (batch.ArrayProperties is { } array)
            {
                var a = new JsonObject();
                if (array.Size is { } size)
                {
                    a["Size"] = size;
                }

                b["ArrayProperties"] = a;
            }

            if (batch.RetryStrategy is { } retry)
            {
                var r = new JsonObject();
                if (retry.Attempts is { } attempts)
                {
                    r["Attempts"] = attempts;
                }

                b["RetryStrategy"] = r;
            }

            d["BatchParameters"] = b;
        }

        if (target.RedshiftDataParameters is { } redshift)
        {
            var r = new JsonObject();
            Put(r, "SecretManagerArn", redshift.SecretManagerArn);
            Put(r, "Database", redshift.Database);
            Put(r, "DbUser", redshift.DbUser);
            Put(r, "Sql", redshift.Sql);
            Put(r, "StatementName", redshift.StatementName);
            if (redshift.WithEvent is { } withEvent)
            {
                r["WithEvent"] = withEvent;
            }

            if (redshift.Sqls is { } sqls)
            {
                r["Sqls"] = new JsonArray([.. sqls.Select(s => (JsonNode?)s)]);
            }

            d["RedshiftDataParameters"] = r;
        }

        if (target.SageMakerPipelineParameters is { } sageMaker)
        {
            var s = new JsonObject();
            if (sageMaker.PipelineParameterList is { } list)
            {
                s["PipelineParameterList"] = new JsonArray([.. list.Select(p => (JsonNode?)new JsonObject { ["Name"] = p.Name, ["Value"] = p.Value })]);
            }

            d["SageMakerPipelineParameters"] = s;
        }

        if (target.RunCommandParameters is { } runCommand)
        {
            var c = new JsonObject();
            if (runCommand.RunCommandTargets is { } targets)
            {
                c["RunCommandTargets"] = new JsonArray([.. targets.Select(t => (JsonNode?)new JsonObject
                {
                    ["Key"] = t.Key,
                    ["Values"] = new JsonArray([.. (t.Values ?? []).Select(v => (JsonNode?)v)]),
                })]);
            }

            d["RunCommandParameters"] = c;
        }

        return d;
    }

    /// <summary><c>{t["Id"]: t for page in pages for t in page["Targets"]}</c>.</summary>
    public static async Task<Dictionary<string, JsonObject>> ById(FidelityContext ctx, string rule, string bus = "default")
    {
        var byId = new Dictionary<string, JsonObject>();
        foreach (var target in await EventsFidelity.Targets(ctx, rule, bus))
        {
            byId[target.Id] = Dict(target);
        }

        return byId;
    }

    private static void Put(JsonObject d, string key, string? value)
    {
        if (value is not null)
        {
            d[key] = value;
        }
    }
}
