// Translated from behavioral/iam/check_list_users_includes_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-users-includes-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUsersIncludesCreated
{
    private const string Check = "list-users-includes-created";

    /// <summary>
    /// ListUsers includes a user we just created, with matching representation.
    /// </summary>
    [Test]
    [DisplayName("iam.list-users-includes-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-user-");
        var created = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = name,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
        var paginator = iam;
        User? found = null;

        await foreach (var page in paginator.Paginators.ListUsers(new ListUsersRequest()).Responses)
        {
            foreach (var user in (page.Users ?? []))
            {
                if (user!.UserName == name)
                {
                    found = user;
                    break;
                }
            }

            if (found is not null)
            {
                break;
            }
        }

        Ensure(found is not null, $"User {name} not found in ListUsers");
        Ensure(found!.Arn == created.Arn, $"Arn mismatch: {found!.Arn} != {created.Arn}");
        Ensure(found!.UserId == created.UserId, $"UserId mismatch: {found!.UserId} != {created.UserId}");
        Ensure(found!.Path == "/", $"expected Path '/', got {Py.Repr(found!.Path)}");
    }
}
