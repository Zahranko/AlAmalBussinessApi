using AlAmalBusiness.Domain.Models.CarChecks;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AlAmalBusiness.Domain.IRepositories.CarChecks
{
    // A car on the fuel page, with its refill count and latest reading.
    public class FuelCarRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? PlateNumber { get; set; }
        public bool IsActive { get; set; }
        public int RefillCount { get; set; }
        public int? LastOdometer { get; set; }
        public DateTime? LastRefillAt { get; set; }
    }

    public class FuelRefillRow
    {
        public int Id { get; set; }
        public int CarId { get; set; }
        public int Odometer { get; set; }
        public decimal Amount { get; set; }
        public decimal? Liters { get; set; }
        public string CreatedById { get; set; } = string.Empty;
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? LastEditedByName { get; set; }
        public DateTime? LastEditedAt { get; set; }
    }

    public interface IFuelRefillRepo
    {
        Task<List<FuelCarRow>> GetCarsAsync();

        // Oldest first (by when it was recorded, then id). from/to are whole
        // days, inclusive; null = no bound.
        Task<List<FuelRefillRow>> GetRefillsAsync(int carId, DateTime? from, DateTime? to);
        Task<FuelRefillRow?> GetRowAsync(int id);

        // Tracked, for the service to change in place.
        Task<FuelRefill?> GetAsync(int id);

        // The highest reading of this car's refills; null when it has none.
        Task<int?> GetLastOdometerAsync(int carId);
        // The readings either side of a refill in the car's order — what an
        // Admin's edit must stay between.
        Task<(int? Before, int? After)> GetNeighbourOdometersAsync(FuelRefill refill);

        void Add(FuelRefill refill);
        void Remove(FuelRefill refill);
        Task SaveChangesAsync();
    }
}
