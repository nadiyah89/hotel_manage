using System;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dotnetdashboard.Data;

public static class SaasAcceptanceDataSeeder
{
    public const string QaPassword = "Password123!";

    public static async Task SeedSaasAcceptanceDataAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var env = scope.ServiceProvider.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>();
        if (env != null && env.IsProduction())
        {
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();

        // 1. TENANT A & PROPERTIES A1, A2
        var tenantA = await db.Tenants.FirstOrDefaultAsync(t => t.TenantCode == "QA-TENANT-A");
        if (tenantA == null)
        {
            tenantA = new Tenant
            {
                TenantCode = "QA-TENANT-A",
                Name = "QA Tenant A",
                LegalName = "QA Hospitality Group A Pvt Ltd",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            db.Tenants.Add(tenantA);
            await db.SaveChangesAsync();
        }

        var propA1 = await db.HotelProperties.FirstOrDefaultAsync(p => p.PropertyCode == "QA-A1-GRAND");
        if (propA1 == null)
        {
            propA1 = new HotelProperty
            {
                TenantId = tenantA.Id,
                PropertyCode = "QA-A1-GRAND",
                Name = "A1 Grand Hotel",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            db.HotelProperties.Add(propA1);
            await db.SaveChangesAsync();
        }

        var propA2 = await db.HotelProperties.FirstOrDefaultAsync(p => p.PropertyCode == "QA-A2-PALACE");
        if (propA2 == null)
        {
            propA2 = new HotelProperty
            {
                TenantId = tenantA.Id,
                PropertyCode = "QA-A2-PALACE",
                Name = "A2 Palace Hotel",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            db.HotelProperties.Add(propA2);
            await db.SaveChangesAsync();
        }

        // 2. TENANT B & PROPERTY B1
        var tenantB = await db.Tenants.FirstOrDefaultAsync(t => t.TenantCode == "QA-TENANT-B");
        if (tenantB == null)
        {
            tenantB = new Tenant
            {
                TenantCode = "QA-TENANT-B",
                Name = "QA Tenant B",
                LegalName = "QA Resorts Group B LLP",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            db.Tenants.Add(tenantB);
            await db.SaveChangesAsync();
        }

        var propB1 = await db.HotelProperties.FirstOrDefaultAsync(p => p.PropertyCode == "QA-B1-RESORT");
        if (propB1 == null)
        {
            propB1 = new HotelProperty
            {
                TenantId = tenantB.Id,
                PropertyCode = "QA-B1-RESORT",
                Name = "B1 Resort",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            db.HotelProperties.Add(propB1);
            await db.SaveChangesAsync();
        }

        // 3. PROPERTY CONFIGURATION (CompanyProfile & PropertyFeatureSettings)
        var profA1 = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propA1.Id);
        if (profA1 == null)
        {
            db.CompanyProfiles.Add(new CompanyProfile
            {
                PropertyId = propA1.Id,
                HotelName = "A1 Grand Hotel",
                Address = "100 Grand Boulevard",
                City = "Bengaluru",
                State = "Karnataka",
                District = "Bengaluru Urban",
                ContactNo = "080-22221111",
                Email = "stay@a1grand.local",
                GstNo = "29AAAAA1111A1Z1"
            });
        }

        var profA2 = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propA2.Id);
        if (profA2 == null)
        {
            db.CompanyProfiles.Add(new CompanyProfile
            {
                PropertyId = propA2.Id,
                HotelName = "A2 Palace Hotel",
                Address = "200 Palace Road",
                City = "Mysuru",
                State = "Karnataka",
                District = "Mysuru",
                ContactNo = "0821-2222222",
                Email = "stay@a2palace.local",
                GstNo = "29AAAAA2222A1Z2"
            });
        }

        var profB1 = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propB1.Id);
        if (profB1 == null)
        {
            db.CompanyProfiles.Add(new CompanyProfile
            {
                PropertyId = propB1.Id,
                HotelName = "B1 Resort",
                Address = "300 Beach Road",
                City = "Goa",
                State = "Goa",
                District = "North Goa",
                ContactNo = "0832-3333333",
                Email = "stay@b1resort.local",
                GstNo = "30BBBBB3333B1Z3"
            });
        }

        // Settings
        if (!await db.PropertyFeatureSettings.AnyAsync(s => s.PropertyId == propA1.Id))
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = propA1.Id, PropertyName = "A1 Grand Hotel" });
        }
        if (!await db.PropertyFeatureSettings.AnyAsync(s => s.PropertyId == propA2.Id))
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = propA2.Id, PropertyName = "A2 Palace Hotel" });
        }
        if (!await db.PropertyFeatureSettings.AnyAsync(s => s.PropertyId == propB1.Id))
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = propB1.Id, PropertyName = "B1 Resort" });
        }
        await db.SaveChangesAsync();

        // 4. ROOMS & CATEGORIES
        var catA1 = await db.RoomCategories.FirstOrDefaultAsync(c => c.PropertyId == propA1.Id);
        if (catA1 == null)
        {
            catA1 = new RoomCategory { PropertyId = propA1.Id, CategoryName = "Grand Deluxe A1", ShortCode = "GDA1", BasePrice = 12000, AreaSqFt = 450 };
            db.RoomCategories.Add(catA1);
            await db.SaveChangesAsync();
        }
        var catA2 = await db.RoomCategories.FirstOrDefaultAsync(c => c.PropertyId == propA2.Id);
        if (catA2 == null)
        {
            catA2 = new RoomCategory { PropertyId = propA2.Id, CategoryName = "Palace Suite A2", ShortCode = "PSA2", BasePrice = 25000, AreaSqFt = 750 };
            db.RoomCategories.Add(catA2);
            await db.SaveChangesAsync();
        }
        var catB1 = await db.RoomCategories.FirstOrDefaultAsync(c => c.PropertyId == propB1.Id);
        if (catB1 == null)
        {
            catB1 = new RoomCategory { PropertyId = propB1.Id, CategoryName = "Resort Villa B1", ShortCode = "RVB1", BasePrice = 30000, AreaSqFt = 900 };
            db.RoomCategories.Add(catB1);
            await db.SaveChangesAsync();
        }

        var roomA1 = await db.Room.FirstOrDefaultAsync(r => r.PropertyId == propA1.Id && r.Name == "A1-101");
        if (roomA1 == null)
        {
            roomA1 = new Room { PropertyId = propA1.Id, RoomCategoryId = catA1.Id, Name = "A1-101", Floor = 1, RoomType = "Grand Deluxe", Price = 12000, Status = 1 };
            db.Room.Add(roomA1);
        }
        var roomA2 = await db.Room.FirstOrDefaultAsync(r => r.PropertyId == propA2.Id && r.Name == "A2-201");
        if (roomA2 == null)
        {
            roomA2 = new Room { PropertyId = propA2.Id, RoomCategoryId = catA2.Id, Name = "A2-201", Floor = 2, RoomType = "Palace Suite", Price = 25000, Status = 1 };
            db.Room.Add(roomA2);
        }
        var roomB1 = await db.Room.FirstOrDefaultAsync(r => r.PropertyId == propB1.Id && r.Name == "B1-301");
        if (roomB1 == null)
        {
            roomB1 = new Room { PropertyId = propB1.Id, RoomCategoryId = catB1.Id, Name = "B1-301", Floor = 3, RoomType = "Resort Villa", Price = 30000, Status = 1 };
            db.Room.Add(roomB1);
        }
        await db.SaveChangesAsync();

        // 5. GUEST PROFILES (Tenant-Scoped)
        var guestA = await db.GuestProfiles.FirstOrDefaultAsync(g => g.TenantId == tenantA.Id && g.MobileNo == "9900011111");
        if (guestA == null)
        {
            guestA = new GuestProfile
            {
                TenantId = tenantA.Id,
                FullName = "VIP Guest Tenant A",
                MobileNo = "9900011111",
                Email = "vipguestA@test.com",
                VipTier = GuestVipTier.VIP,
                Country = "India",
                CreatedAt = DateTime.UtcNow
            };
            db.GuestProfiles.Add(guestA);
        }
        var guestB = await db.GuestProfiles.FirstOrDefaultAsync(g => g.TenantId == tenantB.Id && g.MobileNo == "9900022222");
        if (guestB == null)
        {
            guestB = new GuestProfile
            {
                TenantId = tenantB.Id,
                FullName = "VIP Guest Tenant B",
                MobileNo = "9900022222",
                Email = "vipguestB@test.com",
                VipTier = GuestVipTier.VIP,
                Country = "India",
                CreatedAt = DateTime.UtcNow
            };
            db.GuestProfiles.Add(guestB);
        }
        await db.SaveChangesAsync();

        // 6. OPERATIONAL / FINANCIAL SEED RECORDS
        // Purchases
        if (!await db.Purchases.AnyAsync(p => p.PropertyId == propA1.Id && p.PurchaseInvoiceNo == "VINV-A1-001"))
        {
            db.Purchases.Add(new Purchase
            {
                PropertyId = propA1.Id,
                InvoiceNo = "PUR-A1-001",
                PurchaseInvoiceNo = "VINV-A1-001",
                Supplier = "A1 Fresh Linen Supplies",
                PurchaseAccount = "Operating Supplies",
                InvoiceDate = DateTime.Today,
                Total = 45000,
                PaymentStatus = "Paid"
            });
        }
        if (!await db.Purchases.AnyAsync(p => p.PropertyId == propB1.Id && p.PurchaseInvoiceNo == "VINV-B1-001"))
        {
            db.Purchases.Add(new Purchase
            {
                PropertyId = propB1.Id,
                InvoiceNo = "PUR-B1-001",
                PurchaseInvoiceNo = "VINV-B1-001",
                Supplier = "B1 Coastal Provisions",
                PurchaseAccount = "Operating Supplies",
                InvoiceDate = DateTime.Today,
                Total = 88000,
                PaymentStatus = "Paid"
            });
        }

        // Documents
        if (!await db.DocumentArtifacts.AnyAsync(d => d.PropertyId == propA1.Id && d.DocumentNumber == "DOC-A1-001"))
        {
            db.DocumentArtifacts.Add(new DocumentArtifact
            {
                PropertyId = propA1.Id,
                DocumentType = DocumentTypes.TaxInvoice,
                DocumentNumber = "DOC-A1-001",
                EntityName = "Folio",
                EntityId = "101",
                Title = "Tax Invoice A1-001",
                FileName = "tax-inv-a1-001.pdf",
                ContentType = "text/html",
                HtmlContent = "<h1>A1 Grand Hotel - Tax Invoice</h1>",
                SecureToken = "tok-a1-grand-001",
                GeneratedAt = DateTime.UtcNow,
                GeneratedBy = "System"
            });
        }
        if (!await db.DocumentArtifacts.AnyAsync(d => d.PropertyId == propB1.Id && d.DocumentNumber == "DOC-B1-001"))
        {
            db.DocumentArtifacts.Add(new DocumentArtifact
            {
                PropertyId = propB1.Id,
                DocumentType = DocumentTypes.TaxInvoice,
                DocumentNumber = "DOC-B1-001",
                EntityName = "Folio",
                EntityId = "301",
                Title = "Tax Invoice B1-001",
                FileName = "tax-inv-b1-001.pdf",
                ContentType = "text/html",
                HtmlContent = "<h1>B1 Resort - Tax Invoice</h1>",
                SecureToken = "tok-b1-resort-001",
                GeneratedAt = DateTime.UtcNow,
                GeneratedBy = "System"
            });
        }
        await db.SaveChangesAsync();

        // 7. SEED THE 8 REQUIRED USERS
        await EnsureUserAsync(userManager, db, "superadmin@qa.local", "SharannOS Super Admin", "SharannOSSuperAdmin", null, null, null);
        await EnsureUserAsync(userManager, db, "clientadminA@qa.local", "Client Admin A", "ClientAdmin", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.ClientAdmin), (propA2.Id, UserPropertyAccessRole.ClientAdmin) });
        await EnsureUserAsync(userManager, db, "clientadminB@qa.local", "Client Admin B", "ClientAdmin", tenantB.Id, propB1.Id, new[] { (propB1.Id, UserPropertyAccessRole.ClientAdmin) });
        await EnsureUserAsync(userManager, db, "managerA1@qa.local", "Manager A1 Only", "Manager", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.PropertyManager) });
        await EnsureUserAsync(userManager, db, "managerA1A2@qa.local", "Manager Multi A1 A2", "Manager", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.PropertyManager), (propA2.Id, UserPropertyAccessRole.PropertyManager) });
        await EnsureUserAsync(userManager, db, "frontdeskA1@qa.local", "FrontDesk A1", "FrontDesk", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "housekeepingA1@qa.local", "Housekeeping A1", "Housekeeping", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "kitchenA1@qa.local", "Kitchen A1", "KitchenChef", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "fnbA1@qa.local", "F&B IRD A1", "FnbService", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "accountsA1@qa.local", "Accounts A1", "Accounts", tenantA.Id, propA1.Id, new[] { (propA1.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "staffA2@qa.local", "FrontDesk A2", "FrontDesk", tenantA.Id, propA2.Id, new[] { (propA2.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "staffB1@qa.local", "FrontDesk B1", "FrontDesk", tenantB.Id, propB1.Id, new[] { (propB1.Id, UserPropertyAccessRole.Staff) });
        await EnsureUserAsync(userManager, db, "managerB1@qa.local", "Manager B1 Only", "Manager", tenantB.Id, propB1.Id, new[] { (propB1.Id, UserPropertyAccessRole.PropertyManager) });
    }

    private static async Task EnsureUserAsync(
        UserManager<ApplicationUsers> userManager,
        ApplicationDbContext db,
        string email,
        string name,
        string role,
        int? tenantId,
        int? defaultPropertyId,
        (int PropertyId, string Role)[]? memberships)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user == null)
        {
            user = new ApplicationUsers
            {
                UserName = email,
                Email = email,
                Name = name,
                EmailConfirmed = true,
                status = "1",
                TenantId = tenantId,
                LastSelectedPropertyId = defaultPropertyId
            };
            var createRes = await userManager.CreateAsync(user, QaPassword);
            if (!createRes.Succeeded)
            {
                throw new InvalidOperationException($"Failed to create QA user {email}: {string.Join("; ", createRes.Errors.Select(e => e.Description))}");
            }
        }
        else
        {
            user.TenantId = tenantId;
            user.LastSelectedPropertyId = defaultPropertyId;
            user.status = "1";
            await userManager.UpdateAsync(user);

            // Ensure password is set to QaPassword
            if (!await userManager.CheckPasswordAsync(user, QaPassword))
            {
                var token = await userManager.GeneratePasswordResetTokenAsync(user);
                await userManager.ResetPasswordAsync(user, token, QaPassword);
            }
            if (userManager.SupportsUserLockout)
            {
                await userManager.SetLockoutEndDateAsync(user, null);
                await userManager.ResetAccessFailedCountAsync(user);
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            await userManager.AddToRoleAsync(user, role);
        }

        // Setup memberships
        if (memberships != null && tenantId.HasValue)
        {
            foreach (var (propId, memRole) in memberships)
            {
                var access = await db.UserPropertyAccesses.FirstOrDefaultAsync(a => a.UserId == user.Id && a.PropertyId == propId);
                if (access == null)
                {
                    db.UserPropertyAccesses.Add(new UserPropertyAccess
                    {
                        UserId = user.Id,
                        TenantId = tenantId.Value,
                        PropertyId = propId,
                        AccessRole = memRole,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                }
                else
                {
                    access.AccessRole = memRole;
                    access.IsActive = true;
                }
            }
            await db.SaveChangesAsync();
        }
    }
}
