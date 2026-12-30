using Hrms.Accounts;
using Hrms.Migrator;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// migrate [customer]    creates or updates the database of every customer, or of one
// seed-demo <customer>  adds made-up people to an empty database
// admin <customer> <user name>  creates an administrator, or gives an administrator who is locked out a new password
var configuration = Setup.Configuration();
var command = args.FirstOrDefault();
if (!(command is "migrate" || (command is "seed-demo" && args.Length == 2) || (command is "admin" && args.Length == 3)))
{
    Console.Error.WriteLine("Usage: migrate [customer] | seed-demo <customer> | admin <customer> <user name>");
    return 2;
}

var tenants = args.Length > 1 ? [args[1]] : configuration.GetSection("Tenants").GetChildren().Select(t => t.Key).ToArray();
var failed = 0;
foreach (var tenant in tenants)
{
    try
    {
        await using var services = Setup.Services(configuration, tenant);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        if (command == "migrate")
        {
            await db.Database.MigrateAsync();
            await Defaults.AddMissingAsync(db);
            Console.WriteLine($"{tenant}: up to date");
        }
        else if (command == "admin")
        {
            var password = AccountService.TemporaryPassword();
            var userName = Account.Normalize(args[2]);
            var account = await db.Set<Account>().SingleOrDefaultAsync(a => a.UserName == userName);
            if (account is null)
                db.Add(new Account(userName, args[2], null, [Roles.Administrator], password, temporary: true));
            else if (account.Roles.Contains(Roles.Administrator))
                account.SetPassword(password, temporary: true);
            else
                throw new DomainException("account.role", "This account is not an administrator. An administrator can reset it.");
            await db.SaveChangesAsync();
            Console.WriteLine($"{tenant}: {userName} can sign in with {password} and must then choose a new password.");
        }
        else
        {
            foreach (var line in await DemoData.AddAsync(scope.ServiceProvider))
                Console.WriteLine(line);
        }
    }
    catch (Exception e)
    {
        // One customer's failure must not leave the others on an old version.
        failed++;
        Console.Error.WriteLine($"{tenant}: FAILED: {e.Message}");
    }
}
return failed == 0 ? 0 : 1;

internal partial class Program;
