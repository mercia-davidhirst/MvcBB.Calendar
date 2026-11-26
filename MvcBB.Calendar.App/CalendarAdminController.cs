using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MvcBB.ModKit;

namespace MvcBB.Calendar.App
{
    /// <summary>
    /// The calendar's admin page (Administrators only): its settings and its
    /// categories. Reached from core's Admin Dashboard, the navbar's Admin
    /// dropdown and the admin sidebar (CalendarAppMod.GetAdminItems), and
    /// shown in core's admin layout. The API checks the role again.
    /// </summary>
    [Mod(CalendarAppMod.ModId)]
    [Authorize(Roles = "Administrator")]
    public class CalendarAdminController : Controller
    {
        private static readonly Regex HexColour = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

        private readonly ICalendarService _service;

        public CalendarAdminController(ICalendarService service)
        {
            _service = service;
        }

        public async Task<IActionResult> Index()
        {
            var model = new AdminPageModel();
            try
            {
                var info = await _service.GetInfoAsync();
                model.Settings = info.Settings;
                model.Categories = info.Categories;
            }
            catch (CalendarServiceException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> SaveSettings(bool guestsCanView, PostingPolicy whoCanPost, DayOfWeek firstDayOfWeek, bool showBirthdays) => RunAsync(async () =>
        {
            if (!Enum.IsDefined(whoCanPost)) throw new CalendarServiceException("Please choose who can add public events.");
            if (firstDayOfWeek is not (DayOfWeek.Monday or DayOfWeek.Sunday)) throw new CalendarServiceException("The week can start on Monday or Sunday.");
            await _service.SaveSettingsAsync(new CalendarSettingsDto { GuestsCanView = guestsCanView, WhoCanPost = whoCanPost, FirstDayOfWeek = firstDayOfWeek, ShowBirthdays = showBirthdays });
            TempData["Success"] = "Calendar settings saved.";
        });

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> AddCategory(string? name, string? colour, int sortOrder) => RunAsync(async () =>
        {
            var (cleanName, cleanColour) = Check(name, colour);
            await _service.AddCategoryAsync(cleanName, cleanColour, sortOrder);
            TempData["Success"] = $"Category \"{cleanName}\" added.";
        });

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> UpdateCategory(int id, string? name, string? colour, int sortOrder) => RunAsync(async () =>
        {
            var (cleanName, cleanColour) = Check(name, colour);
            await _service.UpdateCategoryAsync(id, cleanName, cleanColour, sortOrder);
            TempData["Success"] = $"Category \"{cleanName}\" saved.";
        });

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> DeleteCategory(int id) => RunAsync(async () =>
        {
            await _service.DeleteCategoryAsync(id);
            TempData["Success"] = "Category deleted. Its events are now uncategorised.";
        });

        private static (string Name, string Colour) Check(string? name, string? colour)
        {
            var trimmed = name?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) throw new CalendarServiceException("Please give the category a name.");
            if (trimmed.Length > CalendarLimits.CategoryNameLength) throw new CalendarServiceException("A category name can be up to 50 characters.");
            if (colour == null || !HexColour.IsMatch(colour)) throw new CalendarServiceException("Please pick a colour.");
            return (trimmed, colour.ToLowerInvariant());
        }

        private async Task<IActionResult> RunAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (CalendarServiceException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Index));
        }
    }
}
