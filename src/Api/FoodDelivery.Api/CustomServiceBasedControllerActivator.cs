using System.Runtime.CompilerServices;
using Squirrel.Abstractions.Web.Module;
using Squirrel.Web.Module;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace FoodDelivery.Api;

/// <summary>
/// This class will customize built-in <see cref="ServiceBasedControllerActivator"/> class.
/// Ref: https://andrewlock.net/controller-activation-and-dependency-injection-in-asp-net-core-mvc
/// </summary>
public class CustomServiceBasedControllerActivator : IControllerActivator
{
    // ASP.NET Core caches the controller activator in its singleton controller factory, so one
    // activator instance handles every request. Keep the scope per controller instance instead
    // of in a shared field, otherwise a finishing request can dispose another request's scope.
    private readonly ConditionalWeakTable<object, IServiceScope> _serviceScopes = new();

    public object Create(ControllerContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        var controllerAssembly = context.ActionDescriptor.ControllerTypeInfo.Assembly;

        IModuleConfiguration? selectedModuleToRoute = null;
        foreach (var moduleDefinition in context.HttpContext.RequestServices.GetServices<IModuleConfiguration>())
        {
            if (moduleDefinition.GetType().Assembly.GetName().Name == controllerAssembly.GetName().Name)
            {
                selectedModuleToRoute = moduleDefinition;
                break;
            }
        }

        if (selectedModuleToRoute is null)
            throw new Exception("Appropriate module for routed controller not found!");

        var compositionRoot = CompositionRootRegistry.GetByModule(selectedModuleToRoute);

        if (compositionRoot is null)
        {
            throw new Exception(
                $"Appropriate composition root for module `{selectedModuleToRoute.GetType().Name}` not found!");
        }

        var serviceScope = compositionRoot.ServiceProvider.CreateScope();

        try
        {
            Type serviceType = context.ActionDescriptor.ControllerTypeInfo.AsType();

            var controller = serviceScope.ServiceProvider.GetRequiredService(serviceType);

            _serviceScopes.Add(controller, serviceScope);

            return controller;
        }
        catch
        {
            serviceScope.Dispose();
            throw;
        }
    }

    public void Release(ControllerContext context, object controller)
    {
        if (controller is null)
            return;

        if (_serviceScopes.TryGetValue(controller, out var serviceScope))
        {
            _serviceScopes.Remove(controller);
            serviceScope.Dispose();
        }
    }
}
