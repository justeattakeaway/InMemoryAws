// Translated from behavioral/iam/check_create_get_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-get-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateGetRole
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private const string Check = "create-get-role";

    // : Bounded convergence for IAM's eventual consistency (the default class budget).
    private const double ConvergeS = 120.0;

    /// <summary>
    /// CreateRole -&gt; GetRole returns consistent configuration.
    /// </summary>
    [Test]
    [DisplayName("iam.create-get-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = ctx.Account;
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
        var path = $"/sim2real/{FidelityContext.UniqueName("p-")}/";
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = path,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        var resp = await iam.GetRoleAsync(new GetRoleRequest { RoleName = name });
        var role = resp.Role;
        Ensure(role.RoleName == name, $"expected RoleName {Py.Repr(name)}, got {Py.Repr(role.RoleName)}");
        var expectedArn = $"arn:aws:iam::{account}:role{path}{name}";
        Ensure(role.Arn == expectedArn, $"expected Arn {Py.Repr(expectedArn)}, got {Py.Repr(role.Arn)}");
        Ensure(role.Path == path, $"expected Path {Py.Repr(path)}, got {Py.Repr(role.Path)}");
        // Trust policy round-trips (boto3 may return dict or URL-encoded string)
        JsonNode? trust = Document(role.AssumeRolePolicyDocument);

        if (Py.IsString(trust))
        {
            trust = JsonNode.Parse(Uri.UnescapeDataString(trust!.GetValue<string>()));
        }

        Ensure(Py.Equal(trust!["Version"], "2012-10-17"), $"expected Version '2012-10-17', got {Py.Repr(trust?["Version"])}");
        Ensure(trust!["Statement"]!.AsArray().Count == 1, $"expected exactly 1 statement, got {trust!["Statement"]!.AsArray().Count}");
        JsonNode? statement = trust!["Statement"]![0];
        Ensure(Py.Equal(statement!["Effect"], "Allow"), $"expected Effect 'Allow', got {Py.Repr(statement?["Effect"])}");
        Ensure(
            Py.Equal(statement!["Principal"], new JsonObject { ["Service"] = "lambda.amazonaws.com" }),
            $"expected Principal {{'Service': 'lambda.amazonaws.com'}}, got {Py.Repr(statement?["Principal"])}");
        Ensure(Py.Equal(statement!["Action"], "sts:AssumeRole"), $"expected Action 'sts:AssumeRole', got {Py.Repr(statement?["Action"])}");

        async Task<List<string>> Listed()
        {
            var found = new List<string>();
            await foreach (var p in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses)
            {
                foreach (var r in (p.Roles ?? []))
                {
                    found.Add(r.RoleName);
                }
            }

            return found;
        }

        // IAM is eventually consistent: every read after a write converges within a bounded deadline.
        var listed = await Poll(Listed, v => v.SequenceEqual([name]));
        Ensure(listed.SequenceEqual([name]), $"expected ListRoles(PathPrefix) to list exactly the new role, got {Py.Repr(listed)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        // Gone beat 1: GetRole answers NoSuchEntity.
        var refused = await Poll(() => Outcome(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = name })), r => r is not null);
        AssertError(refused!, "NoSuchEntity", 404);
        var expectedMessage = $"The role with name {name} cannot be found.";
        Ensure(refused!.Message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(refused.Message)}");
        // Gone beat 2: the check's own path lists nothing.
        listed = await Poll(Listed, v => v.Count == 0);
        Ensure(listed.Count == 0, $"deleted role still listed under its path: {Py.Repr(listed)}");
        // Gone beat 3: a mutation on the dead role is refused.
        refused = await Error(() => iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = name, Description = "x" }));
        AssertError(refused, "NoSuchEntity", 404);
        expectedMessage = $"The role with name {name} cannot be found.";
        Ensure(refused.Message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(refused.Message)}");
    }

    /// <summary>
    /// Call fn() and return its ClientError response; a call that succeeds raises AssertionError.
    /// </summary>
    private static async Task<AmazonServiceException> Error<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
    }

    /// <summary>
    /// probe() until done(result) or the deadline; returns the last result (the caller asserts it).
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> done, double timeoutS = ConvergeS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var last = await probe();

            if (done(last) || FidelityTime.Monotonic() >= deadline)
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary>
    /// fn()'s ClientError response, or null while the call still succeeds (the poll retries it).
    /// </summary>
    private static async Task<AmazonServiceException?> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        return null;
    }

    /// <summary>
    /// Grade a refusal on code + HTTP status class (4xx vs 5xx) + the exact message.
    /// </summary>
    private static void AssertError(AmazonServiceException resp, string code, int status)
    {
        var err = resp;
        var gotStatus = (int)resp.StatusCode;
        Ensure(err.ErrorCode == code, $"expected {code}, got {Py.Repr(err.ErrorCode)}");
        var lo = (status / 100) * 100;
        Ensure(lo <= gotStatus && gotStatus < lo + 100, $"expected an HTTP {lo / 100}xx (AWS answers {status}) for {code}, got {Py.Repr(gotStatus)}");
        Ensure(!string.IsNullOrEmpty(err.Message), $"expected a non-empty {code} message, got {Py.Repr(err)}");
    }
}
