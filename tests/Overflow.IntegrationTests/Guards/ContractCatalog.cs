using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.DependencyInjection;
using Overflow.Contracts;
using Overflow.IntegrationTests.Infrastructure;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace Overflow.IntegrationTests.Guards;

/// <summary>Reflection helpers describing which service publishes / handles which contract.</summary>
public static class ContractCatalog
{
    /// <summary>The message records in Overflow.Contracts (enums are payload types, not messages).</summary>
    public static IReadOnlyList<Type> MessageContracts { get; } =
        typeof(UserDeleted).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.Namespace == "Overflow.Contracts"
                        && !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)))
            .OrderBy(t => t.Name).ToList();

    /// <summary>Message types a service's Wolverine host has a handler for (its own handler assembly only).</summary>
    public static IReadOnlyList<Type> HandledBy(MessagingFixture fx, string app)
    {
        var host = fx.Hosts[app];
        var runtime = host.Services.GetRequiredService<IWolverineRuntime>();
        var handlerAssembly = runtime.Options.ApplicationAssembly;
        return host.Services.GetRequiredService<HandlerGraph>().Chains
            .Where(c => c.Handlers.Any(h => h.HandlerType.Assembly == handlerAssembly))
            .Select(c => c.MessageType).Distinct().ToList();
    }

    /// <summary>
    /// Service assemblies that construct a contract or a wrapper taking it (IL <c>newobj</c>), i.e. that can publish it.
    /// Scans every method of every type (including async state machines and lambdas) in the service assembly.
    /// </summary>
    public static IReadOnlyList<string> PublishersOf(Type contract, IReadOnlyDictionary<string, Assembly> serviceAssemblies) =>
        serviceAssemblies.Where(kv => Constructs(kv.Value, contract)).Select(kv => kv.Key).Order().ToList();

    private static bool Constructs(Assembly assembly, Type contract)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic |
                                 BindingFlags.DeclaredOnly;
        foreach (var type in assembly.GetTypes())
        {
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                byte[]? il;
                try { il = method.GetMethodBody()?.GetILAsByteArray(); } catch { continue; }
                if (il is null) continue;

                for (var i = 0; i < il.Length - 4; i++)
                {
                    if (il[i] != OpCodes.Newobj.Value) continue;
                    var token = BitConverter.ToInt32(il, i + 1);
                    try
                    {
                        var target = type.Module.ResolveMethod(token,
                            type.IsGenericType ? type.GetGenericArguments() : null,
                            method.IsGenericMethod ? method.GetGenericArguments() : null);
                        if (target?.DeclaringType == contract) return true;
                        // A wrapper built around the contract and then published (e.g. the controller's
                        // PublishNotificationCommand(SendNotification) -> IMessageBus.PublishAsync) counts too.
                        if (target is ConstructorInfo ctor && ctor.GetParameters().Any(p => p.ParameterType == contract))
                            return true;
                    }
                    catch (ArgumentException) { /* operand bytes that merely look like newobj */ }
                }
            }
        }

        return false;
    }
}
