using AlAmalBusiness.DbContext.Infrastructure;
using AlAmalBusiness.Domain.IRepositories.CarChecks;
using AlAmalBusiness.Domain.Models.CarChecks;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlAmalBusiness.Infrastructure.Repository.Imp.CarChecks
{
    public class FuelRefillRepo : IFuelRefillRepo
    {
        private readonly AppDbContext _context;

        public FuelRefillRepo(AppDbContext context)
        {
            _context = context;
        }

        private static IQueryable<FuelRefillRow> Rows(IQueryable<FuelRefill> refills) =>
            refills.AsNoTracking().Select(f => new FuelRefillRow
            {
                Id = f.Id,
                CarId = f.CarId,
                Odometer = f.Odometer,
                Amount = f.Amount,
                Liters = f.Liters,
                CreatedById = f.CreatedById,
                CreatedByName = f.CreatedBy!.FullName ?? f.CreatedBy.UserName,
                CreatedAt = f.CreatedAt,
                LastEditedByName = f.LastEditedBy!.FullName ?? f.LastEditedBy.UserName,
                LastEditedAt = f.LastEditedAt
            });

        public Task<List<FuelCarRow>> GetCarsAsync() =>
            _context.SecurityCars.AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new FuelCarRow
                {
                    Id = c.Id,
                    Name = c.Name,
                    PlateNumber = c.PlateNumber,
                    IsActive = c.IsActive,
                    RefillCount = _context.FuelRefills.Count(f => f.CarId == c.Id),
                    LastOdometer = _context.FuelRefills.Where(f => f.CarId == c.Id).Max(f => (int?)f.Odometer),
                    LastRefillAt = _context.FuelRefills.Where(f => f.CarId == c.Id).Max(f => (DateTime?)f.CreatedAt)
                })
                .ToListAsync();

        public Task<List<FuelRefillRow>> GetRefillsAsync(int carId, DateTime? from, DateTime? to)
        {
            var q = _context.FuelRefills.Where(f => f.CarId == carId);
            if (from != null)
            {
                var start = from.Value.Date;
                q = q.Where(f => f.CreatedAt >= start);
            }
            if (to != null)
            {
                var end = to.Value.Date.AddDays(1);
                q = q.Where(f => f.CreatedAt < end);
            }
            return Rows(q.OrderBy(f => f.CreatedAt).ThenBy(f => f.Id)).ToListAsync();
        }

        public Task<FuelRefillRow?> GetRowAsync(int id) =>
            Rows(_context.FuelRefills.Where(f => f.Id == id)).FirstOrDefaultAsync();

        public Task<FuelRefill?> GetAsync(int id) =>
            _context.FuelRefills.FirstOrDefaultAsync(f => f.Id == id);

        public Task<int?> GetLastOdometerAsync(int carId) =>
            _context.FuelRefills.Where(f => f.CarId == carId).MaxAsync(f => (int?)f.Odometer);

        public async Task<(int? Before, int? After)> GetNeighbourOdometersAsync(FuelRefill refill)
        {
            var others = _context.FuelRefills.AsNoTracking().Where(f => f.CarId == refill.CarId && f.Id != refill.Id);
            var before = await others
                .Where(f => f.CreatedAt < refill.CreatedAt || (f.CreatedAt == refill.CreatedAt && f.Id < refill.Id))
                .MaxAsync(f => (int?)f.Odometer);
            var after = await others
                .Where(f => f.CreatedAt > refill.CreatedAt || (f.CreatedAt == refill.CreatedAt && f.Id > refill.Id))
                .MinAsync(f => (int?)f.Odometer);
            return (before, after);
        }

        public void Add(FuelRefill refill) => _context.FuelRefills.Add(refill);

        public void Remove(FuelRefill refill) => _context.FuelRefills.Remove(refill);

        public Task SaveChangesAsync() => _context.SaveChangesAsync();
    }
}
