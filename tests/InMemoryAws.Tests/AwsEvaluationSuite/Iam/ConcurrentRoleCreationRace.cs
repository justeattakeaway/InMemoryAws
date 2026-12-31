// Translated from behavioral/iam/check_concurrent_role_creation_race.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.concurrent-role-creation-race</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConcurrentRoleCreationRace
{
    private const string Check = "concurrent-role-creation-race";

    private const string TrustPolicy = "{\"Version\": \"2012-10-17\", \"Statement\": [{\"Effect\": \"Allow\", \"Principal\": {\"Service\": \"ec2.amazonaws.com\"}, \"Action\": \"sts:AssumeRole\"}]}";

    /// <summary>
    /// N racers concurrently CreateRole with the SAME RoleName: exactly one must win and the rest must get
    /// EntityAlreadyExists -- IAM name uniqueness must hold under contention.
    /// </summary>
    [Test]
    [DisplayName("iam.concurrent-role-creation-race")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-roleconcur-");
        ctx.OnCleanup(() => BestEffortDeleteRole(iam, roleName));

        var nRacers = 8;

        async Task<(string, string?, string?)> Racer()
        {
            try
            {
                await iam.CreateRoleAsync(new CreateRoleRequest
                {
                    RoleName = roleName,
                    AssumeRolePolicyDocument = TrustPolicy,
                    Tags = [new Tag { Key = "sim2real", Value = Check }],
                });
                return ("ok", null, null);
            }
            catch (AmazonServiceException exc)
            {
                return ("error", exc.ErrorCode, exc.Message);
            }
        }

        (string, string?, string?)[] results;
        using (ctx.Concurrently())
        {
            results = await Task.WhenAll(Enumerable.Range(0, nRacers).Select(_ => FidelityTime.Run(Racer)));
        }

        var successes = results.Where(r => r.Item1 == "ok").ToList();
        var failures = results.Where(r => r.Item1 == "error").ToList();

        Ensure(successes.Count == 1, $"expected exactly 1 winner, got {successes.Count}: {Py.Repr(results)}");
        Ensure(failures.Count == nRacers - 1, $"expected {nRacers - 1} losers, got {failures.Count}: {Py.Repr(results)}");
        Ensure(
            failures.All(r => r.Item2 == "EntityAlreadyExists"),
            $"all losers must get EntityAlreadyExists, got {Py.Repr(failures)}");
        var expected = $"Role with name {roleName} already exists.";

        foreach (var (_, _, message) in failures)
        {
            Ensure(message == expected, $"loser message {Py.Repr(message)}, expected {Py.Repr(expected)}");
        }

        // role must exist exactly once and be usable
        var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.RoleName == roleName, $"expected role {Py.Repr(roleName)} to exist after the race, got {Py.Repr(got.RoleName)}");
    }

    private static async Task BestEffortDeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
