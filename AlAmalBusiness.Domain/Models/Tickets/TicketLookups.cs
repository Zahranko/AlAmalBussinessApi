using System.ComponentModel.DataAnnotations;

namespace AlAmalBusiness.Domain.Models.Tickets
{
    // The ticket app's three admin-maintained lists. Each is retired with
    // IsActive, never deleted, so a ticket that picked an entry keeps it.
    // They are the ticket app's own, deliberately not the CRM's Procedures —
    // the two are maintained for different teams, the same call the
    // appointment page made about its referral sources.

    public class TicketCategory
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string Name { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
    }

    public class TicketProcedure
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string Name { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;

        // Whether a ticket on this procedure may carry Ticket.IsInsurance,
        // which hands it to the insurance desk alone. True for "Open invoice"
        // and nothing else (seeded in DbInitializer) — the rule lives here as
        // data rather than as a name comparison in the service, so renaming
        // the procedure in Settings can't quietly break the routing.
        public bool AllowsInsurance { get; set; }
    }

    // موقع الفاتورة — where the invoice a ticket is about lives. Optional on
    // the ticket and purely descriptive, like the category. Added 2026-12-14.
    public class TicketInvoiceLocation
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string Name { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
    }
}
