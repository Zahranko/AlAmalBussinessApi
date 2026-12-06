using AlAmalBusiness.Application.DTOs.CarChecks;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Interface.CarChecks
{
    // Who is asking, from their token.
    public record FuelActor(string UserId, bool IsAdmin);

    public interface IFuelService
    {
        Task<List<FuelCarResponse>> GetCarsAsync();
        Task<FuelCarLogResponse?> GetLogAsync(int carId, DateTime? from, DateTime? to);
        Task<FuelStatsResponse?> GetStatsAsync(int carId, DateTime? from, DateTime? to);

        Task<CarCheckResult<FuelRefillResponse>> CreateAsync(SaveFuelRefillDTO dto, FuelActor actor);
        Task<CarCheckResult<FuelRefillResponse>> UpdateAsync(int id, SaveFuelRefillDTO dto, FuelActor actor);
        Task<CarCheckResult<bool>> DeleteAsync(int id);
    }
}
