using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MvcBB.Calendar.App.ViewComponents;
using MvcBB.ModKit;
using MvcBB.Shared.Services;

namespace MvcBB.Calendar.App
{
    public class CalendarAppMod : IAppMod
    {
        public const string ModId = "calendar";
        public const string HttpClientName = "CalendarApi";

        public string Id => ModId;
        public string Name => "Calendar";

        public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        {
            var apiBaseUrl = configuration["Api:BaseUrl"]
                ?? throw new InvalidOperationException("Api:BaseUrl is not configured");

            var apiUri = new Uri(apiBaseUrl);

            var httpClient = services.AddHttpClient(HttpClientName, client =>
            {
                client.BaseAddress = apiUri;
                client.DefaultRequestHeaders.Add("Accept", "application/json");
                // A hung API should delay a page by seconds, not HttpClient's 100.
                client.Timeout = TimeSpan.FromSeconds(10);
            });

            // Opt-in (same Api:UseLoopback / Api:LoopbackAddress settings as the
            // forum's own API client): reach a same-server API over loopback.
            if (configuration.GetValue<bool>("Api:UseLoopback"))
            {
                httpClient.ConfigurePrimaryHttpMessageHandler(sp =>
                {
                    var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
                    LoopbackConnector.Apply(handler, apiUri, configuration["Api:LoopbackAddress"],
                        sp.GetRequiredService<ILoggerFactory>().CreateLogger("MvcBB.Calendar.ApiLoopback"));
                    return handler;
                });
            }

            services.AddScoped<ICalendarService, CalendarService>();
            services.AddSingleton<CalendarRateLimiter>();
        }

        public IEnumerable<ModNavItem> GetNavItems()
        {
            yield return new ModNavItem("Calendar", "Calendar", "Index", "bi-calendar-event");
        }

        public IEnumerable<ModSlotContribution> GetSlotContributions()
        {
            yield return new ModSlotContribution(CoreSlots.LayoutHead, typeof(CalendarStylesheetViewComponent));
            yield return new ModSlotContribution(CoreSlots.HomeRight, typeof(CalendarHomeUpcomingViewComponent));
            yield return new ModSlotContribution(CoreSlots.LayoutNavbar, typeof(CalendarRemindersNavViewComponent));
            yield return new ModSlotContribution(CoreSlots.LayoutToasts, typeof(CalendarRemindersToastViewComponent));
        }

        public IEnumerable<ModAdminItem> GetAdminItems()
        {
            yield return new ModAdminItem("Calendar", "CalendarAdmin", "Index", "bi-calendar-event")
            {
                Description = "Event categories, who can add public events, and whether guests can see the calendar.",
                ButtonText = "Manage Calendar"
            };
        }
    }
}
