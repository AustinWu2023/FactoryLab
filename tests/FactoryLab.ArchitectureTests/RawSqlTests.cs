using Microsoft.EntityFrameworkCore;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Npgsql;

namespace FactoryLab.ArchitectureTests;

/// <summary>
/// SQL must stay parameterized. The IL of every FactoryLab assembly is scanned (async state machines and lambdas
/// included), so a call is found wherever it is written.
/// </summary>
public class RawSqlTests
{
    /// <summary>
    /// EF Core APIs that take a ready-made SQL string. Their FormattableString counterparts (FromSql, FromSqlInterpolated,
    /// ExecuteSql, ExecuteSqlInterpolated, SqlQuery) turn every interpolated value into a parameter and stay allowed.
    /// </summary>
    private static readonly string[] BannedEfMethods = ["FromSqlRaw", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "SqlQueryRaw"];

    /// <summary>
    /// ADO.NET commands also take SQL strings, so each type that builds one is reviewed and listed here.
    /// Reviewed: DatabaseInitializer only runs constant SQL with @parameters (advisory lock).
    /// </summary>
    private static readonly string[] ReviewedAdoNetCallers = ["FactoryLab.Api.Infrastructure.DatabaseInitializer"];

    private sealed record Call(string CallerType, string CallerMethod, string CalleeType, string CalleeMethod)
    {
        public override string ToString() => $"{CallerType}.{CallerMethod} → {CalleeType}.{CalleeMethod}";
    }

    private static readonly string TestAssembly = typeof(RawSqlTests).Assembly.GetName().Name + ".dll";

    private static IEnumerable<string> ProductionAssemblies() =>
        Directory.GetFiles(AppContext.BaseDirectory, "FactoryLab.*.dll").Where(p => Path.GetFileName(p) != TestAssembly);

    private static List<Call> Calls(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);
        var calls = new List<Call>();
        foreach (var type in module.GetTypes())
        {
            // Async state machines and lambda closures are nested types: report them under the type the code was written in.
            var outer = type;
            while (outer.DeclaringType is not null) outer = outer.DeclaringType;

            foreach (var method in type.Methods.Where(m => m.HasBody))
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is MethodReference callee)
                    calls.Add(new Call(outer.FullName, method.Name, callee.DeclaringType.FullName, callee.Name));
            }
        }
        return calls;
    }

    private static bool IsBannedEfCall(Call c) =>
        c.CalleeType.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal) && BannedEfMethods.Contains(c.CalleeMethod);

    /// <summary>Creating an ADO.NET command or setting its SQL text, on Npgsql or the System.Data base types.</summary>
    private static bool IsAdoNetCommand(Call c) =>
        (c.CalleeType.StartsWith("Npgsql.", StringComparison.Ordinal) || c.CalleeType.StartsWith("System.Data.", StringComparison.Ordinal)) &&
        (c.CalleeMethod is "CreateCommand" or "CreateBatchCommand" or "set_CommandText" ||
         (c.CalleeMethod == ".ctor" && c.CalleeType.EndsWith("Command", StringComparison.Ordinal)));

    [Fact]
    public void No_raw_sql_string_apis_of_ef_core()
    {
        var violations = ProductionAssemblies().SelectMany(Calls).Where(IsBannedEfCall).Distinct().ToList();

        Assert.True(violations.Count == 0,
            "Raw SQL APIs build SQL from a string, so concatenated input becomes SQL. Use LINQ, or FromSql / ExecuteSql / SqlQuery " +
            "with an interpolated string (each value becomes a parameter):\n" + string.Join("\n", violations));
    }

    [Fact]
    public void Ado_net_commands_only_in_reviewed_types()
    {
        var violations = ProductionAssemblies().SelectMany(Calls)
            .Where(IsAdoNetCommand)
            .Where(c => !ReviewedAdoNetCallers.Contains(c.CallerType))
            .Distinct().ToList();

        Assert.True(violations.Count == 0,
            "ADO.NET commands take SQL strings: use EF Core, or review the code (constant SQL, values only as parameters) " +
            $"and add the type to {nameof(ReviewedAdoNetCallers)}:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void Reviewed_ado_net_callers_still_exist()
    {
        // A stale entry would silently allow a future type of the same name.
        var callers = ProductionAssemblies().SelectMany(Calls).Where(IsAdoNetCommand).Select(c => c.CallerType).ToHashSet();
        Assert.All(ReviewedAdoNetCallers, t => Assert.Contains(t, callers));
    }

    [Fact]
    public void Every_source_project_is_scanned()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "FactoryLab.sln"))) root = Path.GetDirectoryName(root)!;

        var projects = Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension).Order().ToList();
        var scanned = ProductionAssemblies().Select(Path.GetFileNameWithoutExtension).ToHashSet();

        Assert.True(projects.All(scanned.Contains),
            "Add a ProjectReference to these projects in FactoryLab.ArchitectureTests.csproj so their SQL is checked: " +
            string.Join(", ", projects.Where(p => !scanned.Contains(p))));
    }

    [Fact]
    public void Scanner_positive_control()
    {
        // Guards against vacuous rules: the known violations below must be detected.
        var calls = Calls(Path.Combine(AppContext.BaseDirectory, TestAssembly))
            .Where(c => c.CallerType == typeof(RawSqlPositiveControl).FullName).ToList();

        Assert.Contains(calls, c => IsBannedEfCall(c) && c.CalleeMethod == "FromSqlRaw");
        Assert.Contains(calls, c => IsBannedEfCall(c) && c.CalleeMethod == "ExecuteSqlRawAsync");
        Assert.Contains(calls, c => IsAdoNetCommand(c) && c.CalleeType == typeof(NpgsqlCommand).FullName);
        Assert.DoesNotContain(calls, c => IsBannedEfCall(c) && c.CalleeMethod == "FromSql");
    }
}

/// <summary>
/// Never executed: compiled only so <see cref="RawSqlTests.Scanner_positive_control"/> has violations to find.
/// The SQL arrives already built, which the EF1003 analyzer (concatenation at the call site) does not catch but the scan does.
/// </summary>
internal static class RawSqlPositiveControl
{
    public static IQueryable<T> Raw<T>(DbSet<T> set, string sql) where T : class => set.FromSqlRaw(sql);
    public static IQueryable<T> Parameterized<T>(DbSet<T> set, string id) where T : class => set.FromSql($"SELECT * FROM t WHERE id = {id}");
    public static async Task<int> RawAsync(DbContext db, string sql) => await db.Database.ExecuteSqlRawAsync(sql);
    public static NpgsqlCommand Command(string sql) => new(sql);
}
