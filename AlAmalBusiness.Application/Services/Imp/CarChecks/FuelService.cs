using AlAmalBusiness.Application.DTOs.CarChecks;
using AlAmalBusiness.Application.Services.Interface.CarChecks;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories.CarChecks;
using AlAmalBusiness.Domain.Models.CarChecks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.CarChecks
{
    // Fuel (المحروقات): one row per refill of a security car — who recorded
    // it (the signed-in user), the odometer, what was paid and optionally the
    // litres.
    //
    // A car's refills only go forward: a new one may not read lower than the
    // car's latest, and an Admin's edit must stay between its neighbours, so
    // "second − first" is never negative anywhere it is read. Anyone with a
    // fuel role reads a car's log and adds to it; changing or deleting a
    // refill is the Admin's alone (by attribute), as on the other security
    // sheets.
    //
    // The stats are computed here from the period's refills, which for one
    // car are a few a week — one query, no SQL aggregation needed.
    public class FuelService : IFuelService
    {
        private const int MaxOdometer = 9_999_999;
        private const decimal MaxAmount = 10_000m;
        private const decimal MaxLiters = 1_000m;

        private readonly IFuelRefillRepo _repo;
        private readonly ICarCheckRepo _cars;

        public FuelService(IFuelRefillRepo repo, ICarCheckRepo cars)
        {
            _repo = repo;
            _cars = cars;
        }

        public async Task<List<FuelCarResponse>> GetCarsAsync() =>
            (await _repo.GetCarsAsync())
                // A retired car stays listed while it has refills to read.
                .Where(c => c.IsActive || c.RefillCount > 0)
                .Select(ToCar)
                .ToList();

        public async Task<FuelCarLogResponse?> GetLogAsync(int carId, DateTime? from, DateTime? to)
        {
            var car = await FindCarAsync(carId);
            if (car == null) return null;

            var rows = await _repo.GetRefillsAsync(carId, from, to);
            var refills = new List<FuelRefillResponse>(rows.Count);
            for (var i = 0; i < rows.Count; i++)
                refills.Add(ToResponse(rows[i], i > 0 ? rows[i].Odometer - rows[i - 1].Odometer : null));
            refills.Reverse();

            return new FuelCarLogResponse { Car = car, Refills = refills };
        }

        public async Task<FuelStatsResponse?> GetStatsAsync(int carId, DateTime? from, DateTime? to)
        {
            var car = await FindCarAsync(carId);
            if (car == null) return null;

            var rows = await _repo.GetRefillsAsync(carId, from, to);
            var stats = new FuelStatsResponse { Car = car, RefillCount = rows.Count };
            if (rows.Count == 0) return stats;

            var first = rows[0];
            var last = rows[^1];
            stats.FirstOdometer = first.Odometer;
            stats.LastOdometer = last.Odometer;
            stats.TotalKm = last.Odometer - first.Odometer;
            stats.TotalPaid = rows.Sum(r => r.Amount);
            stats.TotalLiters = SumLiters(rows);

            // The last refill's fuel hasn't been driven yet, so it isn't part
            // of what TotalKm cost.
            if (rows.Count > 1 && stats.TotalKm > 0)
                stats.CostPerKm = Math.Round((stats.TotalPaid - last.Amount) / stats.TotalKm, 3);

            for (var i = 1; i < rows.Count; i++)
            {
                var a = rows[i - 1];
                var b = rows[i];
                var distance = b.Odometer - a.Odometer;
                stats.Pairs.Add(new FuelPairResponse
                {
                    FromId = a.Id,
                    FromAt = a.CreatedAt,
                    FromOdometer = a.Odometer,
                    FromAmount = a.Amount,
                    FromLiters = a.Liters,
                    FromByName = a.CreatedByName,
                    ToId = b.Id,
                    ToAt = b.CreatedAt,
                    ToOdometer = b.Odometer,
                    ToAmount = b.Amount,
                    ToLiters = b.Liters,
                    ToByName = b.CreatedByName,
                    Distance = distance,
                    CostPerKm = distance > 0 ? Math.Round(a.Amount / distance, 3) : null,
                    KmPerLiter = distance > 0 && a.Liters is > 0 ? Math.Round(distance / a.Liters.Value, 2) : null
                });
            }

            // A month's km is the pairs that ended in it, so the months add up
            // to TotalKm.
            var kmByMonth = stats.Pairs
                .GroupBy(p => (p.ToAt.Year, p.ToAt.Month))
                .ToDictionary(g => g.Key, g => g.Sum(p => p.Distance));
            stats.Months = rows
                .GroupBy(r => (r.CreatedAt.Year, r.CreatedAt.Month))
                .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
                .Select(g => new FuelMonthResponse
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Refills = g.Count(),
                    Km = kmByMonth.TryGetValue(g.Key, out var km) ? km : 0,
                    Paid = g.Sum(r => r.Amount),
                    Liters = SumLiters(g)
                })
                .ToList();

            return stats;
        }

        public async Task<CarCheckResult<FuelRefillResponse>> CreateAsync(SaveFuelRefillDTO dto, FuelActor actor)
        {
            var car = await _cars.GetCarAsync(dto.CarId);
            if (car == null) return Failed("Pick a car.");
            if (!car.IsActive) return Failed("This car is retired.");

            var invalid = Validate(dto);
            if (invalid != null) return Failed(invalid);

            var last = await _repo.GetLastOdometerAsync(dto.CarId);
            if (last != null && dto.Odometer < last)
                return Failed($"The odometer can't be lower than this car's last refill ({last} km).");

            var refill = new FuelRefill
            {
                CarId = dto.CarId,
                Odometer = dto.Odometer,
                Amount = Math.Round(dto.Amount, 3),
                Liters = dto.Liters == null ? null : Math.Round(dto.Liters.Value, 2),
                CreatedById = actor.UserId,
                CreatedAt = AppClock.Now
            };
            _repo.Add(refill);
            await _repo.SaveChangesAsync();

            return await Done(refill.Id, last == null ? null : dto.Odometer - last);
        }

        public async Task<CarCheckResult<FuelRefillResponse>> UpdateAsync(int id, SaveFuelRefillDTO dto, FuelActor actor)
        {
            var refill = await _repo.GetAsync(id);
            if (refill == null) return new() { NotFound = true };
            if (dto.CarId != 0 && dto.CarId != refill.CarId) return Failed("A refill can't move to another car.");

            var invalid = Validate(dto);
            if (invalid != null) return Failed(invalid);

            var (before, after) = await _repo.GetNeighbourOdometersAsync(refill);
            if (before != null && dto.Odometer < before)
                return Failed($"The odometer can't be lower than the refill before it ({before} km).");
            if (after != null && dto.Odometer > after)
                return Failed($"The odometer can't be higher than the refill after it ({after} km).");

            refill.Odometer = dto.Odometer;
            refill.Amount = Math.Round(dto.Amount, 3);
            refill.Liters = dto.Liters == null ? null : Math.Round(dto.Liters.Value, 2);
            refill.LastEditedById = actor.UserId;
            refill.LastEditedAt = AppClock.Now;
            await _repo.SaveChangesAsync();

            return await Done(refill.Id, before == null ? null : dto.Odometer - before);
        }

        public async Task<CarCheckResult<bool>> DeleteAsync(int id)
        {
            var refill = await _repo.GetAsync(id);
            if (refill == null) return new() { NotFound = true };
            _repo.Remove(refill);
            await _repo.SaveChangesAsync();
            return new() { Success = true, Item = true };
        }

        private static string? Validate(SaveFuelRefillDTO dto)
        {
            if (dto.Odometer <= 0 || dto.Odometer > MaxOdometer) return "Enter the car's odometer in km.";
            if (dto.Amount <= 0 || dto.Amount > MaxAmount) return "Enter the amount paid.";
            if (dto.Liters != null && (dto.Liters <= 0 || dto.Liters > MaxLiters)) return "Litres must be more than 0.";
            return null;
        }

        private async Task<FuelCarResponse?> FindCarAsync(int carId) =>
            (await _repo.GetCarsAsync()).Where(c => c.Id == carId).Select(ToCar).FirstOrDefault();

        private async Task<CarCheckResult<FuelRefillResponse>> Done(int id, int? distance)
        {
            var row = await _repo.GetRowAsync(id);
            return new() { Success = true, Item = ToResponse(row!, distance) };
        }

        // Null unless every refill carries its litres — a partial sum would
        // read as the total.
        private static decimal? SumLiters(IEnumerable<FuelRefillRow> rows)
        {
            decimal sum = 0;
            foreach (var r in rows)
            {
                if (r.Liters == null) return null;
                sum += r.Liters.Value;
            }
            return sum;
        }

        private static CarCheckResult<FuelRefillResponse> Failed(string error) => new() { Error = error };

        private static FuelCarResponse ToCar(FuelCarRow c) => new()
        {
            Id = c.Id,
            Name = c.Name,
            PlateNumber = c.PlateNumber,
            IsActive = c.IsActive,
            RefillCount = c.RefillCount,
            LastOdometer = c.LastOdometer,
            LastRefillAt = c.LastRefillAt
        };

        private static FuelRefillResponse ToResponse(FuelRefillRow r, int? distance) => new()
        {
            Id = r.Id,
            CarId = r.CarId,
            Odometer = r.Odometer,
            Amount = r.Amount,
            Liters = r.Liters,
            DistanceSincePrevious = distance,
            CreatedById = r.CreatedById,
            CreatedByName = r.CreatedByName,
            CreatedAt = r.CreatedAt,
            LastEditedByName = r.LastEditedByName,
            LastEditedAt = r.LastEditedAt
        };
    }
}
