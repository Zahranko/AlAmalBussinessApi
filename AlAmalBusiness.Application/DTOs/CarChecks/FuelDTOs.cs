using System;
using System.Collections.Generic;

namespace AlAmalBusiness.Application.DTOs.CarChecks
{
    // A refill's fields — the create body, and an Admin's update (a full
    // replace; the car can't change, the recorder and time never do).
    public class SaveFuelRefillDTO
    {
        public int CarId { get; set; }
        public int Odometer { get; set; }
        public decimal Amount { get; set; }
        public decimal? Liters { get; set; }
    }

    public class FuelCarResponse
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? PlateNumber { get; set; }
        public bool IsActive { get; set; }
        public int RefillCount { get; set; }
        public int? LastOdometer { get; set; }
        public DateTime? LastRefillAt { get; set; }
    }

    public class FuelRefillResponse
    {
        public int Id { get; set; }
        public int CarId { get; set; }
        public int Odometer { get; set; }
        public decimal Amount { get; set; }
        public decimal? Liters { get; set; }
        // Odometer minus the previous refill's, in the list it was read in;
        // null for the first one.
        public int? DistanceSincePrevious { get; set; }
        public string CreatedById { get; set; } = string.Empty;
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? LastEditedByName { get; set; }
        public DateTime? LastEditedAt { get; set; }
    }

    // GET cars/{id}/refills — the car and its refills, newest first.
    public class FuelCarLogResponse
    {
        public FuelCarResponse Car { get; set; } = new();
        public List<FuelRefillResponse> Refills { get; set; } = new();
    }

    // Two consecutive refills side by side: the distance between them, what
    // was paid at each, and the cost per km of the fuel bought at the first
    // (the fuel that drove that distance).
    public class FuelPairResponse
    {
        public int FromId { get; set; }
        public DateTime FromAt { get; set; }
        public int FromOdometer { get; set; }
        public decimal FromAmount { get; set; }
        public decimal? FromLiters { get; set; }
        public string? FromByName { get; set; }
        public int ToId { get; set; }
        public DateTime ToAt { get; set; }
        public int ToOdometer { get; set; }
        public decimal ToAmount { get; set; }
        public decimal? ToLiters { get; set; }
        public string? ToByName { get; set; }
        // Second − first.
        public int Distance { get; set; }
        // FromAmount / Distance; null when the distance is 0.
        public decimal? CostPerKm { get; set; }
        // Distance / FromLiters; null without litres or with no distance.
        public decimal? KmPerLiter { get; set; }
    }

    public class FuelMonthResponse
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int Refills { get; set; }
        // Distances of the pairs whose second refill fell in this month.
        public int Km { get; set; }
        public decimal Paid { get; set; }
        public decimal? Liters { get; set; }
    }

    // GET cars/{id}/stats (Admin). Everything is over the refills recorded
    // in the period, oldest to newest.
    public class FuelStatsResponse
    {
        public FuelCarResponse Car { get; set; } = new();
        public int RefillCount { get; set; }
        public int? FirstOdometer { get; set; }
        public int? LastOdometer { get; set; }
        // Last − first.
        public int TotalKm { get; set; }
        // Every refill in the period, first to last.
        public decimal TotalPaid { get; set; }
        public decimal? TotalLiters { get; set; }
        // Paid for the fuel that drove TotalKm (every refill but the last),
        // over TotalKm; null with fewer than two refills.
        public decimal? CostPerKm { get; set; }
        public List<FuelMonthResponse> Months { get; set; } = new();
        public List<FuelPairResponse> Pairs { get; set; } = new();
    }
}
