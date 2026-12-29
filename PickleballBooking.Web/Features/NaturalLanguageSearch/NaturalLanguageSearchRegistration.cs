namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public static class NaturalLanguageSearchRegistration
{
    public static IServiceCollection AddNaturalLanguageSearch(
        this IServiceCollection services,
        string? apiKey,
        string? model)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            services.AddSingleton<IAvailabilityRequestInterpreter>(serviceProvider =>
                new GeminiAvailabilityRequestInterpreter(
                    apiKey,
                    model ?? "gemini-3.1-flash-lite",
                    serviceProvider.GetRequiredService<ILogger<GeminiAvailabilityRequestInterpreter>>()));
            services.AddScoped<AvailabilitySearchService>();
        }

        return services;
    }
}
