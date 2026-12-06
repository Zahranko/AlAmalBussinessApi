using AlAmalBusiness.Domain.Constants;
using System;

namespace AlAmalBusiness.Domain.Models.CarChecks
{
    // One fuel refill of a security car (المحروقات): the odometer when it was
    // filled, what was paid, and optionally how many litres.
    //
    // Whoever is signed in records it (CreatedById), never typed. Refills of
    // one car go forward: a new one may not read lower on the odometer than
    // the car's latest. Only an Admin changes or deletes one afterwards
    // (LastEditedBy* records that they did).
    //
    // The distance between two consecutive refills, and so the cost per km,
    // is computed when read, never stored.
    public class FuelRefill
    {
        public int Id { get; set; }

        public int CarId { get; set; }
        public SecurityCar? Car { get; set; }

        // عداد السيارة (km)
        public int Odometer { get; set; }

        // المبلغ المدفوع (JOD)
        public decimal Amount { get; set; }

        // عدد اللترات — optional, the receipt doesn't always say.
        public decimal? Liters { get; set; }

        public string CreatedById { get; set; } = string.Empty;
        public User? CreatedBy { get; set; }

        // Jordan time.
        public DateTime CreatedAt { get; set; } = AppClock.Now;

        public string? LastEditedById { get; set; }
        public User? LastEditedBy { get; set; }
        public DateTime? LastEditedAt { get; set; }
    }
}
