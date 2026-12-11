using System.ComponentModel.DataAnnotations;
using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class DataAnnotationsConfigValidatorCollectionTests
{
    private const int DefaultDepth = 8;

    public sealed class EndpointOptions
    {
        [Required]
        public string Url { get; set; } = "https://localhost";

        [Range(1, 65535)]
        public int Port { get; set; } = 443;
    }

    public sealed class GatewayOptions
    {
        public List<EndpointOptions?> Endpoints { get; set; } = [];
    }

    public sealed class ArrayGatewayOptions
    {
        public EndpointOptions[] Endpoints { get; set; } = [];
    }

    public sealed class TenantOptions
    {
        [Required]
        public string Name { get; set; } = "Tenant";
    }

    public sealed class TenantsOptions
    {
        public Dictionary<string, TenantOptions?> Tenants { get; set; } = [];
    }

    public sealed class ScalarListOptions
    {
        public List<string?> Names { get; set; } = [];

        public List<int> Ports { get; set; } = [];
    }

    private static DataAnnotationsConfigValidator<GatewayOptions> Validator(int maxDepth = DefaultDepth) =>
        new(recurse: true, maxDepth);

    private static EndpointOptions Valid() => new();

    [Fact]
    public void Validate_InvalidListElement_ReportsIndexedPath()
    {
        var options = new GatewayOptions
        {
            Endpoints = [Valid(), new EndpointOptions { Port = 0 }],
        };

        ConfigValidationResult result = Validator().Validate(options, current: null);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.StartsWith("Endpoints[1].Port: ", result.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_MultipleInvalidElements_ReportsEach()
    {
        var options = new GatewayOptions
        {
            Endpoints = [new EndpointOptions { Url = string.Empty }, new EndpointOptions { Port = 0 }],
        };

        ConfigValidationResult result = Validator().Validate(options, current: null);

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.StartsWith("Endpoints[0].Url: ", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.StartsWith("Endpoints[1].Port: ", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_ArrayOfModels_IsValidated()
    {
        var options = new ArrayGatewayOptions
        {
            Endpoints = [new EndpointOptions { Port = 0 }],
        };

        ConfigValidationResult result = new DataAnnotationsConfigValidator<ArrayGatewayOptions>().Validate(options, current: null);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.StartsWith("Endpoints[0].Port: ", result.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_DictionaryOfModels_ReportsKeyedPath()
    {
        var options = new TenantsOptions
        {
            Tenants = new Dictionary<string, TenantOptions?> { ["acme"] = new TenantOptions { Name = string.Empty } },
        };

        ConfigValidationResult result = new DataAnnotationsConfigValidator<TenantsOptions>().Validate(options, current: null);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.StartsWith("Tenants[acme].Name: ", result.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ListOfStringsAndInts_IsIgnored()
    {
        var options = new ScalarListOptions
        {
            Names = ["", null, "alpha"],
            Ports = [0, -1],
        };

        ConfigValidationResult result = new DataAnnotationsConfigValidator<ScalarListOptions>().Validate(options, current: null);

        Assert.Same(ConfigValidationResult.Success, result);
    }

    [Fact]
    public void Validate_NullElement_IsSkipped()
    {
        var options = new GatewayOptions
        {
            Endpoints = [null, Valid()],
        };

        ConfigValidationResult result = Validator().Validate(options, current: null);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_RecurseFalse_DoesNotEnterCollections()
    {
        var options = new GatewayOptions
        {
            Endpoints = [new EndpointOptions { Port = 0 }],
        };

        ConfigValidationResult result = new DataAnnotationsConfigValidator<GatewayOptions>(recurse: false).Validate(options, current: null);

        Assert.Same(ConfigValidationResult.Success, result);
    }

    [Fact]
    public void Validate_SameElementInstanceTwice_ReportedOnce()
    {
        EndpointOptions shared = new() { Port = 0 };
        var options = new GatewayOptions
        {
            Endpoints = [shared, shared],
        };

        ConfigValidationResult result = Validator().Validate(options, current: null);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.StartsWith("Endpoints[0].Port: ", result.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_CollectionDeeperThanMaxDepth_IsNotValidated()
    {
        var options = new GatewayOptions
        {
            Endpoints = [new EndpointOptions { Port = 0 }],
        };

        ConfigValidationResult result = Validator(maxDepth: 0).Validate(options, current: null);

        Assert.Same(ConfigValidationResult.Success, result);
    }
}
