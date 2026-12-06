using AlAmalBusiness.Application.DTOs.CarChecks;
using AlAmalBusiness.Application.Services.Interface.CarChecks;
using AlAmalBusiness.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

namespace AlAmalBusiness.Api.Area.CarChecks.Controllers
{
    // Fuel (المحروقات): each refill of a security car. Every security role
    // reads a car's log and records a refill as themselves; changing or
    // deleting one, and the stats, are the Admin's.
    //
    // Answers: the refill on success, { message } with 400 for a broken rule,
    // 404 for an unknown car or refill.
    [ApiController]
    [Route("api/[controller]")]
    [EnableRateLimiting("PerUserLimit")]
    [Authorize(Roles = FuelAccess)]
    public class FuelController : ControllerBase
    {
        private const string FuelAccess =
            nameof(AppRoles.Driver) + "," + nameof(AppRoles.SecurityEmp) + "," +
            nameof(AppRoles.SecurityManager) + "," + nameof(AppRoles.Admin);

        private readonly IFuelService _fuel;

        public FuelController(IFuelService fuel)
        {
            _fuel = fuel;
        }

        private FuelActor Actor => new(
            User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            User.IsInRole(nameof(AppRoles.Admin)));

        // Active cars (plus retired ones with refills), each with its refill
        // count and latest odometer.
        [HttpGet("cars")]
        public async Task<ActionResult<List<FuelCarResponse>>> GetCars() => Ok(await _fuel.GetCarsAsync());

        // The car and its refills, newest first; from/to are whole days.
        [HttpGet("cars/{carId:int}/refills")]
        public async Task<IActionResult> GetLog(int carId, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
        {
            var log = await _fuel.GetLogAsync(carId, from, to);
            return log == null ? NotFound() : Ok(log);
        }

        // Totals, months and consecutive pairs over the period's refills.
        [HttpGet("cars/{carId:int}/stats")]
        [Authorize(Roles = nameof(AppRoles.Admin))]
        public async Task<IActionResult> GetStats(int carId, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
        {
            var stats = await _fuel.GetStatsAsync(carId, from, to);
            return stats == null ? NotFound() : Ok(stats);
        }

        [HttpPost("refills")]
        public Task<IActionResult> Create(SaveFuelRefillDTO dto) => Run(() => _fuel.CreateAsync(dto, Actor));

        [HttpPut("refills/{id:int}")]
        [Authorize(Roles = nameof(AppRoles.Admin))]
        public Task<IActionResult> Update(int id, SaveFuelRefillDTO dto) => Run(() => _fuel.UpdateAsync(id, dto, Actor));

        [HttpDelete("refills/{id:int}")]
        [Authorize(Roles = nameof(AppRoles.Admin))]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _fuel.DeleteAsync(id);
            return result.NotFound ? NotFound() : NoContent();
        }

        private async Task<IActionResult> Run(Func<Task<CarCheckResult<FuelRefillResponse>>> action)
        {
            var result = await action();
            if (result.NotFound) return NotFound();
            if (!result.Success) return BadRequest(new { message = result.Error });
            return Ok(result.Item);
        }
    }
}
