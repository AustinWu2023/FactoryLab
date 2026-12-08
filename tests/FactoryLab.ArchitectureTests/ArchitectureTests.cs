using System.Reflection;
using Microsoft.EntityFrameworkCore;
using NetArchTest.Rules;

namespace FactoryLab.ArchitectureTests;

public class ArchitectureTests
{
    private static readonly Assembly[] Modules =
    [
        typeof(Modules.Factory.FactoryModule).Assembly,
        typeof(Modules.Device.DeviceModule).Assembly,
        typeof(Modules.Template.TemplateModule).Assembly,
        typeof(Modules.Scenario.ScenarioModule).Assembly,
        typeof(Modules.Simulation.SimulationModule).Assembly,
        typeof(Modules.Monitoring.MonitoringModule).Assembly,
    ];

    private static readonly Assembly Core = typeof(Simulation.Core.Engine.SimulationEngine).Assembly;
    private static readonly Assembly Contracts = typeof(Contracts.FactoryLabJson).Assembly;
    private static readonly Assembly SharedKernel = typeof(SharedKernel.PagedResult<>).Assembly;
    private static readonly Assembly Worker = typeof(Simulation.Worker.SimulationRunManager).Assembly;
    private static readonly Assembly Messaging = typeof(Infrastructure.Messaging.RabbitMqOptions).Assembly;

    private static string Name(Assembly a) => a.GetName().Name!;

    public static TheoryData<string> ModuleNames() => new(Modules.Select(Name));

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Modules_do_not_depend_on_other_modules(string module)
    {
        var assembly = Modules.Single(m => Name(m) == module);
        var others = Modules.Where(m => m != assembly).Select(Name).ToArray();

        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(others).GetResult();
        Assert.True(result.IsSuccessful, $"{module} depends on another module: {string.Join(", ", result.FailingTypeNames ?? [])}");

        var references = assembly.GetReferencedAssemblies().Select(r => r.Name).ToList();
        Assert.DoesNotContain(references, r => others.Contains(r));
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Module_persistence_and_domain_types_are_not_public(string module)
    {
        var assembly = Modules.Single(m => Name(m) == module);
        var publicDbContexts = assembly.GetExportedTypes().Where(t => typeof(DbContext).IsAssignableFrom(t)).ToList();
        Assert.Empty(publicDbContexts);

        var result = Types.InAssembly(assembly).That().ResideInNamespaceEndingWith(".Domain").Should().NotBePublic().GetResult();
        Assert.True(result.IsSuccessful, $"Public domain types: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Module_domain_does_not_depend_on_infrastructure(string module)
    {
        var assembly = Modules.Single(m => Name(m) == module);
        var result = Types.InAssembly(assembly).That().ResideInNamespaceEndingWith(".Domain")
            .ShouldNot().HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ", "MQTTnet", "FastEndpoints",
                $"{module}.Infrastructure", $"{module}.Features")
            .GetResult();
        Assert.True(result.IsSuccessful, $"Domain depends on infrastructure: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Fact]
    public void Dependency_detection_positive_control()
    {
        // Guards against vacuous rules: a known dependency must be detected.
        var result = Types.InAssembly(typeof(Modules.Simulation.SimulationModule).Assembly)
            .ShouldNot().HaveDependencyOn("FactoryLab.Infrastructure.Messaging").GetResult();
        Assert.False(result.IsSuccessful);
    }

    [Fact]
    public void Simulation_core_is_pure()
    {
        var result = Types.InAssembly(Core).ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ", "MQTTnet", "Microsoft.AspNetCore",
                "FactoryLab.Modules", "FactoryLab.Infrastructure")
            .GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Shared_contracts_do_not_depend_on_implementations()
    {
        foreach (var assembly in new[] { Contracts, SharedKernel })
        {
            var result = Types.InAssembly(assembly).ShouldNot()
                .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ", "MQTTnet", "FastEndpoints",
                    "FactoryLab.Modules", "FactoryLab.Infrastructure", "FactoryLab.Simulation")
                .GetResult();
            Assert.True(result.IsSuccessful, $"{Name(assembly)}: {string.Join(", ", result.FailingTypeNames ?? [])}");
        }
    }

    [Fact]
    public void Worker_does_not_touch_the_api_database_or_modules()
    {
        var references = Worker.GetReferencedAssemblies().Select(r => r.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("FactoryLab.Modules", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.StartsWith("Npgsql", StringComparison.Ordinal));
    }

    [Fact]
    public void Assistant_is_a_standalone_http_client_of_the_api()
    {
        // The Assistant host only reads through the public HTTP API: no modules, database, broker or API host.
        var assistant = typeof(Assistant.AssistantChatService).Assembly;
        var references = assistant.GetReferencedAssemblies().Select(r => r.Name!).ToList();
        string[] forbidden = ["FactoryLab.Modules", "FactoryLab.Infrastructure", "FactoryLab.Simulation", "FactoryLab.Api",
            "Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ", "MQTTnet", "FastEndpoints"];
        Assert.DoesNotContain(references, r => forbidden.Any(f => r.StartsWith(f, StringComparison.Ordinal)));
    }

    [Fact]
    public void Messaging_infrastructure_does_not_depend_on_modules()
    {
        var result = Types.InAssembly(Messaging).ShouldNot().HaveDependencyOn("FactoryLab.Modules").GetResult();
        Assert.True(result.IsSuccessful);
    }

    [Fact]
    public void Project_graph_has_no_cycles()
    {
        var all = Modules.Concat([Core, Contracts, SharedKernel, Worker, Messaging]).ToDictionary(Name);
        var visiting = new HashSet<string>();
        var done = new HashSet<string>();

        void Visit(string name, Stack<string> path)
        {
            if (done.Contains(name)) return;
            Assert.True(visiting.Add(name), $"Cycle: {string.Join(" -> ", path.Reverse())} -> {name}");
            path.Push(name);
            foreach (var r in all[name].GetReferencedAssemblies().Select(r => r.Name!).Where(all.ContainsKey)) Visit(r, path);
            path.Pop();
            visiting.Remove(name);
            done.Add(name);
        }

        foreach (var name in all.Keys) Visit(name, new Stack<string>());
    }
}
