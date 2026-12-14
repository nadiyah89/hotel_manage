using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Helpers;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.CurrentProperty)]
    public class ManageRoomController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly ITenantContext? _tenantContext;

        public ManageRoomController(ApplicationDbContext context, IWebHostEnvironment webHostEnvironment, ITenantContext? tenantContext = null)
        {
            _context = context;
            _webHostEnvironment = webHostEnvironment;
            _tenantContext = tenantContext;
        }

        public async Task<IActionResult> Index()
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var rooms = await _context.Room
                .Include(r => r.RoomCategory)
                .Where(r => r.Status == 1 && r.PropertyId == propertyId)
                .OrderBy(r => r.Floor)
                .ThenBy(r => r.Name)
                .ToListAsync();

            var roomIds = rooms.Select(r => r.ID).ToList();
            var roomOps = await _context.RoomOperations
                .AsNoTracking()
                .Where(o => roomIds.Contains(o.RoomId))
                .ToDictionaryAsync(o => o.RoomId);

            var activeStayRows = await _context.CheckIns
                .AsNoTracking()
                .Where(c => c.PropertyId == propertyId && !_context.StayDepartures.Any(d => d.CheckInId == c.Id))
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.Id)
                .ToListAsync();

            var activeStays = activeStayRows
                .GroupBy(c => c.RoomId)
                .ToDictionary(g => g.Key, g => g.First());

            ViewBag.RoomOps = roomOps;
            ViewBag.ActiveStays = activeStays;

            return View(rooms);
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.CurrentProperty)]
        public async Task<IActionResult> CreateView(int? categoryId = null)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            ViewBag.Categories = _context.RoomCategories
                .Where(c => c.IsActive && c.PropertyId == propertyId)
                .OrderBy(c => c.SortOrder)
                .ToList();
            ViewBag.SelectedCategoryId = categoryId;
            return View();
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.CurrentProperty)]
        public async Task<IActionResult> CreateView(Room model)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var userId = User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            // --- SERVER-GENERATED FIELDS ---
            model.CreatedBy = userId ?? "Unknown";
            model.CreatedAt = DateTime.Now;
            model.UpdatedAt = DateTime.Now;
            model.PropertyId = propertyId;

            // --- SERVER-SIDE NUMERIC FIELDS ---
            if (Request.Form != null)
            {
                int ParseOrDefault(string key, int defaultValue)
                {
                    var val = Request.Form[key];
                    return int.TryParse(val, out var num) ? num : defaultValue;
                }

                model.Floor = ParseOrDefault("Floor", 0);
                model.Occupancy = ParseOrDefault("Occupancy", 1);
                model.Price = ParseOrDefault("Price", 0);
                model.Extension = ParseOrDefault("Extension", 0);
                model.Adult = ParseOrDefault("Adult", 1);
                model.Children = ParseOrDefault("Children", 0);
                model.ExtraAdult = ParseOrDefault("ExtraAdult", 0);

                var catIdVal = Request.Form["RoomCategoryId"];
                if (int.TryParse(catIdVal, out var parsedCatId) && parsedCatId > 0)
                {
                    model.RoomCategoryId = parsedCatId;
                }
            }

            // Sync category name and category id
            if (model.RoomCategoryId.HasValue && model.RoomCategoryId.Value > 0)
            {
                var cat = _context.RoomCategories.FirstOrDefault(c => c.Id == model.RoomCategoryId.Value && c.PropertyId == propertyId);
                if (cat != null)
                {
                    model.RoomType = cat.CategoryName;
                }
            }
            else if (!string.IsNullOrWhiteSpace(model.RoomType))
            {
                var cat = _context.RoomCategories.FirstOrDefault(c => c.PropertyId == propertyId && c.CategoryName.ToLower() == model.RoomType.Trim().ToLower());
                if (cat != null)
                {
                    model.RoomCategoryId = cat.Id;
                }
            }

            // --- FILE UPLOAD VALIDATION ---
            var uploadError = FileUploadValidator.ValidateImages(
                model.ImageFile1, model.ImageFile2, model.ImageFile3, model.ImageFile4);
            if (uploadError != null)
            {
                return Json(new { status = 400, message = uploadError });
            }

            // --- VALIDATE ONLY USER INPUT FIELDS ---
            var validationContext = new ValidationContext(model);
            var validationResults = new System.Collections.Generic.List<ValidationResult>();
            bool isValid = Validator.TryValidateObject(model, validationContext, validationResults, true);

            if (!isValid)
            {
                var errors = validationResults.Select(vr => new
                {
                    Key = vr.MemberNames.FirstOrDefault() ?? "Unknown",
                    Errors = new[] { vr.ErrorMessage }
                }).ToList();
                return Json(new { status = 400, message = "Validation failed", errors });
            }

            // --- FILE UPLOADS ---
            string uploadFolder = System.IO.Path.Combine(_webHostEnvironment.WebRootPath, "uploads", "rooms");
            System.IO.Directory.CreateDirectory(uploadFolder);

            string UploadImage(IFormFile? file)
            {
                if (file == null || file.Length == 0) return string.Empty;
                string uniqueFileName = Guid.NewGuid().ToString() + "_" + file.FileName;
                string filePath = System.IO.Path.Combine(uploadFolder, uniqueFileName);
                using (var fs = new System.IO.FileStream(filePath, System.IO.FileMode.Create))
                {
                    file.CopyTo(fs);
                }
                return uniqueFileName;
            }

            model.RoomImage1 = UploadImage(model.ImageFile1);
            model.RoomImage2 = UploadImage(model.ImageFile2);
            model.RoomImage3 = UploadImage(model.ImageFile3);
            model.RoomImage4 = UploadImage(model.ImageFile4);

            _context.Room.Add(model);
            _context.SaveChanges();

            // Initialize operational status for Housekeeping & Room Board
            if (!_context.RoomOperations.Any(o => o.RoomId == model.ID))
            {
                _context.RoomOperations.Add(new Dotnetdashboard.Domain.Operations.RoomOperation
                {
                    RoomId = model.ID,
                    CleaningStatus = Dotnetdashboard.Domain.Operations.CleaningStatus.Clean,
                    Notes = $"Initial setup under {model.RoomType}",
                    UpdatedAt = DateTime.UtcNow,
                    UpdatedBy = model.CreatedBy
                });
                _context.SaveChanges();
            }

            return Json(new { status = 200, message = "Room created successfully" });
        }

        [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.Room, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> View(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == id && r.PropertyId == propertyId && r.Status != 3);
            if (room == null)
                return NotFound();
            return View(room);
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.Room, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> Edit(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == id && r.PropertyId == propertyId);
            if (room == null)
                return NotFound();
            return View(room);
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.Room, "model.ID", RequireCurrentProperty = true)]
        public async Task<IActionResult> Edit(Room model)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == model.ID && r.PropertyId == propertyId);
            if (room == null)
                return NotFound();

            // --- FILE UPLOAD VALIDATION ---
            var uploadError = FileUploadValidator.ValidateImages(
                model.ImageFile1, model.ImageFile2, model.ImageFile3, model.ImageFile4);
            if (uploadError != null)
            {
                ModelState.AddModelError(string.Empty, uploadError);
                return View(model);
            }

            room.Name = model.Name;
            room.Floor = model.Floor;
            room.RoomType = model.RoomType;
            room.BedType = model.BedType;
            room.Occupancy = model.Occupancy;
            room.Price = model.Price;
            room.Extension = model.Extension;
            room.Adult = model.Adult;
            room.Children = model.Children;
            room.ExtraAdult = model.ExtraAdult;
            room.Amenity = model.Amenity;
            room.Status = model.Status;
            room.UpdatedAt = DateTime.Now;

            // --- FILE UPLOADS ---
            string uploadFolder = System.IO.Path.Combine(_webHostEnvironment.WebRootPath, "uploads", "rooms");
            System.IO.Directory.CreateDirectory(uploadFolder);

            string UploadImage(IFormFile? file)
            {
                if (file == null || file.Length == 0) return string.Empty;
                string uniqueFileName = Guid.NewGuid().ToString() + "_" + file.FileName;
                string filePath = System.IO.Path.Combine(uploadFolder, uniqueFileName);
                using (var fs = new System.IO.FileStream(filePath, System.IO.FileMode.Create))
                {
                    file.CopyTo(fs);
                }
                return uniqueFileName;
            }

            if (model.ImageFile1 != null) room.RoomImage1 = UploadImage(model.ImageFile1);
            if (model.ImageFile2 != null) room.RoomImage2 = UploadImage(model.ImageFile2);
            if (model.ImageFile3 != null) room.RoomImage3 = UploadImage(model.ImageFile3);
            if (model.ImageFile4 != null) room.RoomImage4 = UploadImage(model.ImageFile4);

            _context.SaveChanges();
            return RedirectToAction("Index");
        }

        [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.Room, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> Delete(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == id && r.PropertyId == propertyId);
            if (room == null)
                return NotFound();
            return View(room);
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.Room, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == id && r.PropertyId == propertyId);
            if (room == null)
                return NotFound();

            room.Status = 3;
            room.UpdatedAt = DateTime.Now;
            _context.SaveChanges();
            return RedirectToAction("Index");
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.Room, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> Restore(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == id && r.PropertyId == propertyId);
            if (room == null)
                return NotFound();

            room.Status = 1;
            room.UpdatedAt = DateTime.Now;
            _context.SaveChanges();
            return RedirectToAction("Index");
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.Room, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> UpdateStatus(int id, int status)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var room = _context.Room.FirstOrDefault(r => r.ID == id && r.PropertyId == propertyId);
            if (room == null)
                return Json(new { status = 404, message = "Room not found" });

            room.Status = status;
            room.UpdatedAt = DateTime.Now;
            _context.SaveChanges();
            return Json(new { status = 200, message = "Status updated successfully" });
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            if (_tenantContext == null)
            {
                throw new HotelScopeUnavailableException();
            }

            var context = await _tenantContext.GetCurrentAsync();
            return context.PropertyId;
        }
    }
}
