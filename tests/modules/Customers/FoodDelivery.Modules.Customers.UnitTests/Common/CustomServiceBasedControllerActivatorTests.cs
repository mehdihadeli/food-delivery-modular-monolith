using System.Reflection;
using FoodDelivery.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Squirrel.Abstractions.Web.Module;
using Squirrel.Web.Module;

namespace FoodDelivery.Modules.Customers.UnitTests.Common;

public class CustomServiceBasedControllerActivatorTests : CustomerModuleUnitTestBase
{
    [Fact]
    public void releasing_one_controller_disposes_only_its_own_request_scope()
    {
        // ASP.NET Core caches the controller activator inside the singleton
        // DefaultControllerFactory, so one activator instance serves every request.
        var module = new TestModuleConfiguration();
        var moduleServices = new ServiceCollection();
        moduleServices.AddScoped<ScopedProbe>();
        moduleServices.AddTransient<ScopeProbeController>();
        var moduleProvider = moduleServices.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
        });
        var compositionRoot = new CompositionRoot(moduleProvider, module);
        CompositionRootRegistry.Add(compositionRoot);

        try
        {
            var appServices = new ServiceCollection();
            appServices.AddLogging();
            appServices.AddControllers();
            appServices.AddSingleton<IModuleConfiguration>(module);
            appServices.Replace(ServiceDescriptor.Transient<IControllerActivator, CustomServiceBasedControllerActivator>());
            using var appProvider = appServices.BuildServiceProvider();

            var controllerFactory = appProvider.GetRequiredService<IControllerFactory>();

            var firstContext = CreateControllerContext(appProvider);
            var secondContext = CreateControllerContext(appProvider);

            // Two requests are in flight at the same time: both controllers are
            // created before either request completes and releases its controller.
            var first = (ScopeProbeController)controllerFactory.CreateController(firstContext);
            var second = (ScopeProbeController)controllerFactory.CreateController(secondContext);

            // The first request finishes. This must dispose only the first request's
            // scope; the second request must still resolve its scoped services.
            controllerFactory.ReleaseController(firstContext, first);

            var resolved = second.Services.GetService(typeof(ScopedProbe));

            resolved.Should().NotBeNull();

            controllerFactory.ReleaseController(secondContext, second);

            var act = () => second.Services.GetService(typeof(ScopedProbe));
            act.Should().Throw<ObjectDisposedException>();
        }
        finally
        {
            CompositionRootRegistry.Remove(compositionRoot);
            moduleProvider.Dispose();
        }
    }

    private static ControllerContext CreateControllerContext(IServiceProvider requestServices)
    {
        var httpContext = new DefaultHttpContext { RequestServices = requestServices };
        var descriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = typeof(ScopeProbeController).GetTypeInfo(),
        };
        return new ControllerContext(new ActionContext(httpContext, new RouteData(), descriptor));
    }

    private sealed class ScopedProbe
    {
    }

    private sealed class ScopeProbeController(IServiceProvider services)
    {
        public IServiceProvider Services { get; } = services;
    }

    // Must live in the same assembly as ScopeProbeController so the activator
    // matches this module to the test controller.
    private sealed class TestModuleConfiguration : IModuleConfiguration
    {
        public WebApplicationBuilder AddModuleServices(WebApplicationBuilder builder) => builder;

        public Task<WebApplication> ConfigureModule(WebApplication app) => Task.FromResult(app);

        public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints;
    }
}
