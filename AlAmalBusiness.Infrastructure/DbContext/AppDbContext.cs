using AlAmalBusiness.Domain.Models;
using AlAmalBusiness.Domain.Models.AiTeam;
using AlAmalBusiness.Domain.Models.Appointments;
using AlAmalBusiness.Domain.Models.Attendance;
using AlAmalBusiness.Domain.Models.CarChecks;
using AlAmalBusiness.Domain.Models.CRM;
using AlAmalBusiness.Domain.Models.Feedback;
using AlAmalBusiness.Domain.Models.Mammograms;
using AlAmalBusiness.Domain.Models.Questionnaires;
using AlAmalBusiness.Domain.Models.Tickets;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AlAmalBusiness.DbContext.Infrastructure;

public class AppDbContext : IdentityDbContext<User>
{

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }
      public DbSet<Departments> Departments { get; set; }
      public DbSet<UserDepartment> UserDepartments { get; set; }
      public DbSet<Lead> Leads { get; set; }
      public DbSet<Doctors> Doctors { get; set; }
      public DbSet<Procedures> Procedures { get; set; }
      public DbSet<ReferalSource> Referals { get; set; }
      public DbSet<ClosedReason> ClosedReasons { get; set; }
      public DbSet<LeadHistory> LeadHistories { get; set; }
      public DbSet<LeadCall> LeadCalls { get; set; }
      public DbSet<DeletedLead> DeletedLeads { get; set; }
      public DbSet<RefreshToken> RefreshTokens { get; set; }
      public DbSet<LeadEditRequest> LeadEditRequests { get; set; }
      public DbSet<DeviceToken> DeviceTokens { get; set; }
      public DbSet<PatientFeedback> Feedbacks { get; set; }
      public DbSet<FeedbackHistory> FeedbackHistories { get; set; }
      public DbSet<Questionnaire> Questionnaires { get; set; }
      public DbSet<QuestionnaireQuestion> QuestionnaireQuestions { get; set; }
      public DbSet<QuestionnaireSubmission> QuestionnaireSubmissions { get; set; }
      public DbSet<QuestionnaireAnswer> QuestionnaireAnswers { get; set; }
      public DbSet<QuestionnaireReportRun> QuestionnaireReportRuns { get; set; }
      public DbSet<AppointmentRequest> AppointmentRequests { get; set; }
      public DbSet<AppointmentHistory> AppointmentHistories { get; set; }
      public DbSet<AppointmentReferralSource> AppointmentReferralSources { get; set; }
      public DbSet<Ticket> Tickets { get; set; }
      public DbSet<TicketHistory> TicketHistories { get; set; }
      public DbSet<TicketCategory> TicketCategories { get; set; }
      public DbSet<TicketProcedure> TicketProcedures { get; set; }
      public DbSet<TicketInvoiceLocation> TicketInvoiceLocations { get; set; }
      public DbSet<MaintenanceTicket> MaintenanceTickets { get; set; }
      public DbSet<MaintenanceTicketHistory> MaintenanceTicketHistories { get; set; }
      public DbSet<MammogramSheet> MammogramSheets { get; set; }
      public DbSet<MammogramRecord> MammogramRecords { get; set; }
      public DbSet<MammogramReport> MammogramReports { get; set; }
      public DbSet<MammogramAppointment> MammogramAppointments { get; set; }
      public DbSet<MammogramAppointmentHistory> MammogramAppointmentHistories { get; set; }
      public DbSet<AttendanceCode> AttendanceCodes { get; set; }
      public DbSet<AttendanceSheet> AttendanceSheets { get; set; }
      public DbSet<AttendanceRow> AttendanceRows { get; set; }
      public DbSet<AttendanceEntry> AttendanceEntries { get; set; }
      public DbSet<SecurityCar> SecurityCars { get; set; }
      public DbSet<CarCheckSheet> CarCheckSheets { get; set; }
      public DbSet<CarCheckDay> CarCheckDays { get; set; }
      public DbSet<CarTrip> CarTrips { get; set; }
      public DbSet<FuelRefill> FuelRefills { get; set; }
      public DbSet<AiPost> AiPosts { get; set; }
      public DbSet<AiPostEvent> AiPostEvents { get; set; }
      public DbSet<AiPostImage> AiPostImages { get; set; }
      public DbSet<AiTemplate> AiTemplates { get; set; }
      public DbSet<AiAnalysis> AiAnalyses { get; set; }
      public DbSet<AiAnalysisMessage> AiAnalysisMessages { get; set; }
      public DbSet<AiDecision> AiDecisions { get; set; }
      public DbSet<AiUsage> AiUsages { get; set; }
      public DbSet<AiTeamSettings> AiTeamSettings { get; set; }
      public DbSet<AiCompetitor> AiCompetitors { get; set; }
      public DbSet<AiRun> AiRuns { get; set; }


    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // A staff number belongs to one person.
        modelBuilder.Entity<User>().HasIndex(u => u.EmployeeNumber).IsUnique().HasFilter("[EmployeeNumber] IS NOT NULL");

        modelBuilder.Entity<User>()
            .HasOne(u => u.Department)
            .WithMany(d => d.Users)
            .HasForeignKey(u => u.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        // The extra departments a user may read (see UserDepartment). One row
        // per grant, so the pair is the key. Deleting the account takes its
        // grants with it; a department in use still can't be deleted, which is
        // the same Restrict the home department above has.
        modelBuilder.Entity<UserDepartment>(b =>
        {
            b.HasKey(x => new { x.UserId, x.DepartmentId });

            b.HasOne(x => x.User)
                .WithMany(u => u.ExtraDepartments)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // No navigation on the Departments side: nothing reads a
            // department's granted users, and the lookup model stays as it is.
            b.HasOne(x => x.Department)
                .WithMany()
                .HasForeignKey(x => x.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        
        modelBuilder.Entity<Lead>()
            .HasOne(l => l.CreatedBy)
            .WithMany(u => u.CreatedLeads)
            .HasForeignKey(l => l.CreatedById)
            .OnDelete(DeleteBehavior.Restrict); 

        
        modelBuilder.Entity<Lead>()
            .HasOne(l => l.ClaimedBy)
            .WithMany(u => u.ClaimedLeads)
            .HasForeignKey(l => l.ClaimedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Lead>()
            .HasOne(l => l.ClosedReason)
            .WithMany(r => r.Leads)
            .HasForeignKey(l => l.ClosedReasonId)
            .OnDelete(DeleteBehavior.Restrict);

        // Every list page filters on Status (open vs. completed) and sorts by
        // CreatedDate DESC with OFFSET/FETCH, and the queue/KPI counts range
        // on CreatedDate — without these both the COUNT and the page were a
        // full scan + sort of Leads on every request.
        modelBuilder.Entity<Lead>().HasIndex(l => new { l.Status, l.CreatedDate });
        modelBuilder.Entity<Lead>().HasIndex(l => l.CreatedDate);

        // Bounded lengths so these stop being nvarchar(max) LOB columns (read
        // off-row, un-indexable). Sized generously above anything real.
        modelBuilder.Entity<Lead>().Property(l => l.Name).HasMaxLength(200);
        modelBuilder.Entity<Lead>().Property(l => l.NickName).HasMaxLength(100);
        modelBuilder.Entity<Lead>().Property(l => l.PhoneNum).HasMaxLength(32);
        modelBuilder.Entity<Lead>().Property(l => l.CountryKey).HasMaxLength(10);

        // Dashboard "successes" KPI filters LeadHistories on Type + ResultingStatus.
        modelBuilder.Entity<LeadHistory>().HasIndex(h => new { h.Type, h.ResultingStatus });

        // Calendar feed reads each lead's latest call (ORDER BY CreatedAt DESC
        // per LeadId); the plain FK index only covers LeadId.
        modelBuilder.Entity<LeadCall>().HasIndex(c => new { c.LeadId, c.CreatedAt });

        modelBuilder.Entity<LeadHistory>()
            .HasOne(h => h.Lead)
            .WithMany()
            .HasForeignKey(h => h.LeadId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<LeadHistory>()
            .HasOne(h => h.Actor)
            .WithMany()
            .HasForeignKey(h => h.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<LeadHistory>()
            .HasOne(h => h.Doctor)
            .WithMany()
            .HasForeignKey(h => h.DoctorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<LeadHistory>()
            .HasOne(h => h.ClosedReason)
            .WithMany()
            .HasForeignKey(h => h.ClosedReasonId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<LeadCall>()
            .HasOne(c => c.Lead)
            .WithMany()
            .HasForeignKey(c => c.LeadId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<RefreshToken>()
            .HasOne(t => t.User)
            .WithMany()
            .HasForeignKey(t => t.UserId)
            // Deleting a user takes their sessions with them; nothing else
            // references these rows.
            .OnDelete(DeleteBehavior.Cascade);

        // Every refresh looks a token up by its hash, so this is the one
        // index that matters. Unique because a hash collision would mean two
        // sessions sharing a credential.
        modelBuilder.Entity<RefreshToken>()
            .HasIndex(t => t.TokenHash)
            .IsUnique();

        // Supports "revoke everything for this user" and the expiry sweep.
        modelBuilder.Entity<RefreshToken>()
            .HasIndex(t => new { t.UserId, t.ExpiresAt });

        modelBuilder.Entity<LeadCall>()
            .HasOne(c => c.Actor)
            .WithMany()
            .HasForeignKey(c => c.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        // Admin soft delete: a deleted lead disappears from every Leads query
        // (queues, calendar, dashboards, KPIs, exports) without touching each
        // one. The recycle-bin queries in LeadRepo opt out with
        // IgnoreQueryFilters(). LeadHistories/LeadCalls are read by LeadId, so
        // anything aggregating them across leads must exclude deleted leads
        // itself (see LeadHistoryRepo.SucceededInRange).
        modelBuilder.Entity<Lead>().HasQueryFilter(l => !l.IsDeleted);

        modelBuilder.Entity<DeletedLead>()
            .HasOne(d => d.Lead)
            .WithMany()
            .HasForeignKey(d => d.LeadId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<DeletedLead>()
            .HasOne(d => d.DeletedBy)
            .WithMany()
            .HasForeignKey(d => d.DeletedById)
            .OnDelete(DeleteBehavior.Restrict);

        // One recycle-bin row per deleted lead; the list sorts by DeletedAt.
        modelBuilder.Entity<DeletedLead>().HasIndex(d => d.LeadId).IsUnique();
        modelBuilder.Entity<DeletedLead>().HasIndex(d => d.DeletedAt);

        // ---------- Lead edit requests (2026-11-22) ----------
        // Cascade from the lead (a lead is only ever soft-deleted, so this
        // never fires in practice); Restrict on every user and lookup so a
        // review record never silently loses who asked or what they picked.
        modelBuilder.Entity<LeadEditRequest>()
            .HasOne(r => r.Lead).WithMany().HasForeignKey(r => r.LeadId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<LeadEditRequest>()
            .HasOne(r => r.RequestedBy).WithMany().HasForeignKey(r => r.RequestedById).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeadEditRequest>()
            .HasOne(r => r.ReviewedBy).WithMany().HasForeignKey(r => r.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeadEditRequest>()
            .HasOne(r => r.Doctor).WithMany().HasForeignKey(r => r.DoctorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeadEditRequest>()
            .HasOne(r => r.Referal).WithMany().HasForeignKey(r => r.ReferalId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeadEditRequest>()
            .HasOne(r => r.Procedure).WithMany().HasForeignKey(r => r.ProcedureId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeadEditRequest>().Property(r => r.Description).HasMaxLength(8000);
        modelBuilder.Entity<LeadEditRequest>().HasIndex(r => new { r.Status, r.RequestedAt });
        modelBuilder.Entity<LeadEditRequest>().HasIndex(r => new { r.LeadId, r.Status });
        modelBuilder.Entity<LeadEditRequest>().HasIndex(r => new { r.RequestedById, r.RequestedAt });

        // ---------- Push device tokens (2026-11-22) ----------
        modelBuilder.Entity<DeviceToken>()
            .HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<DeviceToken>().HasIndex(d => d.Token).IsUnique();
        modelBuilder.Entity<DeviceToken>().HasIndex(d => d.UserId);

        // ---------- Feedback ----------

        // Restrict, so retiring a department (IsActive = false) is the only
        // way it ever leaves the picker — old patient messages keep pointing
        // at the department they were actually sent to.
        modelBuilder.Entity<PatientFeedback>()
            .HasOne(f => f.Department)
            .WithMany()
            .HasForeignKey(f => f.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PatientFeedback>()
            .HasOne(f => f.AssignedTo)
            .WithMany()
            .HasForeignKey(f => f.AssignedToId)
            .OnDelete(DeleteBehavior.Restrict);

        // The reference number is the patient's only handle on their message,
        // and staff look messages up by it — so it is both unique and indexed.
        modelBuilder.Entity<PatientFeedback>()
            .HasIndex(f => f.ReferenceNumber)
            .IsUnique();

        // The inbox always filters on the caller's department and sorts by
        // CreatedDate DESC with OFFSET/FETCH; without this both the COUNT and
        // the page are a full scan + sort of Feedbacks on every request.
        modelBuilder.Entity<PatientFeedback>().HasIndex(f => new { f.DepartmentId, f.CreatedDate });
        modelBuilder.Entity<PatientFeedback>().HasIndex(f => new { f.Status, f.CreatedDate });

        // Bounded lengths so these stop being nvarchar(max) LOB columns (read
        // off-row, un-indexable) — the search predicate runs over three of
        // them. Details is deliberately left unbounded: it is free text the
        // patient wrote, and no list query selects it.
        modelBuilder.Entity<PatientFeedback>().Property(f => f.ReferenceNumber).HasMaxLength(32);
        modelBuilder.Entity<PatientFeedback>().Property(f => f.FirstName).HasMaxLength(60);
        modelBuilder.Entity<PatientFeedback>().Property(f => f.LastName).HasMaxLength(60);
        modelBuilder.Entity<PatientFeedback>().Property(f => f.PhoneCountryCode).HasMaxLength(6);
        modelBuilder.Entity<PatientFeedback>().Property(f => f.PhoneNumber).HasMaxLength(32);
        modelBuilder.Entity<PatientFeedback>().Property(f => f.SubmittedFromIp).HasMaxLength(64);
        modelBuilder.Entity<PatientFeedback>().Property(f => f.UserAgent).HasMaxLength(400);

        modelBuilder.Entity<FeedbackHistory>()
            .HasOne(h => h.Feedback)
            .WithMany()
            .HasForeignKey(h => h.FeedbackId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<FeedbackHistory>()
            .HasOne(h => h.Actor)
            .WithMany()
            .HasForeignKey(h => h.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        // The timeline is always read as one message's entries in order.
        modelBuilder.Entity<FeedbackHistory>().HasIndex(h => new { h.FeedbackId, h.CreatedAt });

        modelBuilder.Entity<FeedbackHistory>().Property(h => h.FromDepartmentName).HasMaxLength(200);
        modelBuilder.Entity<FeedbackHistory>().Property(h => h.ToDepartmentName).HasMaxLength(200);

        // ---------- Questionnaires ----------

        // Restrict, like PatientFeedback: a department is retired with
        // IsActive, never deleted out from under its questionnaires.
        modelBuilder.Entity<Questionnaire>()
            .HasOne(q => q.Department)
            .WithMany()
            .HasForeignKey(q => q.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Questionnaire>()
            .HasOne(q => q.CreatedBy)
            .WithMany()
            .HasForeignKey(q => q.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        // The slug is the public page's address, so it must be unique; the
        // public lookup reads by it on every page open.
        modelBuilder.Entity<Questionnaire>().HasIndex(q => q.Slug).IsUnique();
        modelBuilder.Entity<Questionnaire>().Property(q => q.Slug).HasMaxLength(60);
        modelBuilder.Entity<Questionnaire>().Property(q => q.Title).HasMaxLength(200);
        modelBuilder.Entity<Questionnaire>().Property(q => q.Description).HasMaxLength(1000);

        modelBuilder.Entity<QuestionnaireQuestion>()
            .HasOne(x => x.Questionnaire)
            .WithMany(q => q.Questions)
            .HasForeignKey(x => x.QuestionnaireId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<QuestionnaireQuestion>().Property(x => x.Text).HasMaxLength(500);

        modelBuilder.Entity<QuestionnaireSubmission>()
            .HasOne(s => s.Questionnaire)
            .WithMany()
            .HasForeignKey(s => s.QuestionnaireId)
            .OnDelete(DeleteBehavior.Cascade);

        // Every results query is "this questionnaire's submissions in a period".
        modelBuilder.Entity<QuestionnaireSubmission>().HasIndex(s => new { s.QuestionnaireId, s.CreatedDate });
        modelBuilder.Entity<QuestionnaireSubmission>().Property(s => s.SubmittedFromIp).HasMaxLength(64);
        modelBuilder.Entity<QuestionnaireSubmission>().Property(s => s.UserAgent).HasMaxLength(400);
        modelBuilder.Entity<QuestionnaireSubmission>().Property(s => s.Name).HasMaxLength(100);
        modelBuilder.Entity<QuestionnaireSubmission>().Property(s => s.PhoneNumber).HasMaxLength(20);
        modelBuilder.Entity<QuestionnaireSubmission>().Property(s => s.Notes).HasMaxLength(2000);

        // The monthly report's once-per-month guarantee rests on this index.
        modelBuilder.Entity<QuestionnaireReportRun>().HasIndex(r => new { r.Year, r.Month }).IsUnique();

        modelBuilder.Entity<QuestionnaireAnswer>()
            .HasOne(a => a.Submission)
            .WithMany(s => s.Answers)
            .HasForeignKey(a => a.SubmissionId)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict, not Cascade: a questionnaire already cascades to answers
        // through its submissions, and SQL Server refuses a second cascade
        // path. Nothing needs it anyway — an answered question is archived,
        // never deleted.
        modelBuilder.Entity<QuestionnaireAnswer>()
            .HasOne(a => a.Question)
            .WithMany(x => x.Answers)
            .HasForeignKey(a => a.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        // A text answer's prose. Bounded so it isn't a LOB — the per-question
        // page reads these a page at a time and the export writes them into a
        // cell, and neither wants an nvarchar(max) scan.
        modelBuilder.Entity<QuestionnaireAnswer>().Property(a => a.Text).HasMaxLength(2000);

        // ---------- Appointments ----------

        // Restrict, like PatientFeedback: a department is retired with
        // IsActive, never deleted out from under the requests sent to it.
        modelBuilder.Entity<AppointmentRequest>()
            .HasOne(a => a.Department)
            .WithMany()
            .HasForeignKey(a => a.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AppointmentRequest>()
            .HasOne(a => a.ReferralSource)
            .WithMany()
            .HasForeignKey(a => a.ReferralSourceId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AppointmentRequest>()
            .HasOne(a => a.AssignedTo)
            .WithMany()
            .HasForeignKey(a => a.AssignedToId)
            .OnDelete(DeleteBehavior.Restrict);

        // The inbox always filters on the caller's department and sorts by
        // CreatedDate DESC with OFFSET/FETCH; without these both the COUNT
        // and the page are a full scan + sort on every request. Same shape as
        // the Feedbacks indexes, for the same reason.
        modelBuilder.Entity<AppointmentRequest>().HasIndex(a => new { a.DepartmentId, a.CreatedDate });
        modelBuilder.Entity<AppointmentRequest>().HasIndex(a => new { a.Status, a.CreatedDate });
        modelBuilder.Entity<AppointmentRequest>().HasIndex(a => a.CreatedDate);

        // Bounded lengths so these stop being nvarchar(max) LOB columns (read
        // off-row, un-indexable) — the search predicate runs over two of
        // them. Details is deliberately left unbounded at the column level
        // beyond its 2000-char cap: it is free text the patient wrote, and no
        // list query selects it.
        modelBuilder.Entity<AppointmentRequest>().Property(a => a.FullName).HasMaxLength(120);
        modelBuilder.Entity<AppointmentRequest>().Property(a => a.PhoneCountryCode).HasMaxLength(6);
        modelBuilder.Entity<AppointmentRequest>().Property(a => a.PhoneNumber).HasMaxLength(32);
        modelBuilder.Entity<AppointmentRequest>().Property(a => a.Details).HasMaxLength(2000);
        modelBuilder.Entity<AppointmentRequest>().Property(a => a.SubmittedFromIp).HasMaxLength(64);
        modelBuilder.Entity<AppointmentRequest>().Property(a => a.UserAgent).HasMaxLength(400);

        modelBuilder.Entity<AppointmentHistory>()
            .HasOne(h => h.Appointment)
            .WithMany()
            .HasForeignKey(h => h.AppointmentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AppointmentHistory>()
            .HasOne(h => h.Actor)
            .WithMany()
            .HasForeignKey(h => h.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        // The timeline is always read as one request's entries in order.
        modelBuilder.Entity<AppointmentHistory>().HasIndex(h => new { h.AppointmentId, h.CreatedAt });

        modelBuilder.Entity<AppointmentHistory>().Property(h => h.FromDepartmentName).HasMaxLength(200);
        modelBuilder.Entity<AppointmentHistory>().Property(h => h.ToDepartmentName).HasMaxLength(200);

        // A unique name backs the service's own duplicate check against a race.
        modelBuilder.Entity<AppointmentReferralSource>().Property(r => r.Name).HasMaxLength(200);
        modelBuilder.Entity<AppointmentReferralSource>().HasIndex(r => r.Name).IsUnique();

        // ---------- Mammograms ----------

        // One sheet per month — the "open a sheet" action relies on this
        // against a double-click race.
        modelBuilder.Entity<MammogramSheet>().HasIndex(s => new { s.Year, s.Month }).IsUnique();

        modelBuilder.Entity<MammogramSheet>()
            .HasOne(s => s.CreatedBy)
            .WithMany()
            .HasForeignKey(s => s.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        // Only an empty sheet may be deleted (MammogramService), so the
        // cascade never actually takes rows with it; it just keeps EF from
        // needing a second step.
        modelBuilder.Entity<MammogramRecord>()
            .HasOne(r => r.Sheet)
            .WithMany(s => s.Records)
            .HasForeignKey(r => r.SheetId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MammogramRecord>()
            .HasOne(r => r.CreatedBy)
            .WithMany()
            .HasForeignKey(r => r.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        // A sheet is read in visit order; the follow-up list (and the future
        // WhatsApp reminder job) by follow-up date, filtered on reminder state.
        modelBuilder.Entity<MammogramRecord>().HasIndex(r => new { r.SheetId, r.VisitDate });
        modelBuilder.Entity<MammogramRecord>().HasIndex(r => new { r.FollowUpDate, r.ReminderStatus });
        modelBuilder.Entity<MammogramRecord>().HasIndex(r => new { r.FollowUpDate2, r.Reminder2Status });
        modelBuilder.Entity<MammogramRecord>().HasIndex(r => r.PatientMrn);

        modelBuilder.Entity<MammogramRecord>().Property(r => r.PatientMrn).HasMaxLength(20);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.FullName).HasMaxLength(200);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.Tech).HasMaxLength(100);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.BiRads).HasMaxLength(10);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.Recommendation).HasMaxLength(1000);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.PhoneCountryCode).HasMaxLength(6);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.PhoneNumber).HasMaxLength(32);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.ContactNote).HasMaxLength(1000);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.ReminderMessageId).HasMaxLength(128);
        modelBuilder.Entity<MammogramRecord>().Property(r => r.Reminder2MessageId).HasMaxLength(128);

        // Saved report-builder definitions. A unique name backs the service's
        // duplicate check, so "BI-RADS by month" is one report, not three.
        modelBuilder.Entity<MammogramReport>().HasIndex(r => r.Name).IsUnique();
        modelBuilder.Entity<MammogramReport>()
            .HasOne(r => r.CreatedBy)
            .WithMany()
            .HasForeignKey(r => r.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        // Mammogram appointments (the day calendar). The overlap check and the
        // day view both read one day of one room; the lists read by status and
        // by when it was booked.
        modelBuilder.Entity<MammogramAppointment>().HasIndex(a => new { a.AppointmentAt, a.Room });
        modelBuilder.Entity<MammogramAppointment>().HasIndex(a => new { a.Status, a.AppointmentAt });
        modelBuilder.Entity<MammogramAppointment>().HasIndex(a => a.CreatedAt);

        modelBuilder.Entity<MammogramAppointment>()
            .HasOne(a => a.CreatedBy)
            .WithMany()
            .HasForeignKey(a => a.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MammogramAppointment>().Property(a => a.FullName).HasMaxLength(200);
        modelBuilder.Entity<MammogramAppointment>().Property(a => a.PhoneCountryCode).HasMaxLength(6);
        modelBuilder.Entity<MammogramAppointment>().Property(a => a.PhoneNumber).HasMaxLength(32);
        modelBuilder.Entity<MammogramAppointment>().Property(a => a.Notes).HasMaxLength(2000);
        modelBuilder.Entity<MammogramAppointment>().Property(a => a.ReferringDoctor).HasMaxLength(100);
        modelBuilder.Entity<MammogramAppointment>().Property(a => a.ReceivingDoctor).HasMaxLength(100);

        modelBuilder.Entity<MammogramAppointmentHistory>()
            .HasOne(h => h.Appointment)
            .WithMany(a => a.History)
            .HasForeignKey(h => h.AppointmentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MammogramAppointmentHistory>()
            .HasOne(h => h.Actor)
            .WithMany()
            .HasForeignKey(h => h.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MammogramAppointmentHistory>().HasIndex(h => new { h.AppointmentId, h.CreatedAt });
        modelBuilder.Entity<MammogramAppointmentHistory>().Property(h => h.Note).HasMaxLength(2000);

        // ---------- Attendance ----------

        // A unique code backs the service's duplicate check against a race.
        modelBuilder.Entity<AttendanceCode>().HasIndex(c => c.Code).IsUnique();
        modelBuilder.Entity<AttendanceCode>().Property(c => c.Hours).HasPrecision(5, 2);

        // One sheet per department per month — opening a month for several
        // departments relies on this against a double-click race.
        modelBuilder.Entity<AttendanceSheet>().HasIndex(s => new { s.Year, s.Month, s.DepartmentId }).IsUnique();
        modelBuilder.Entity<AttendanceSheet>().HasIndex(s => new { s.DepartmentId, s.Year, s.Month });
        modelBuilder.Entity<AttendanceSheet>().Property(s => s.RequiredHours).HasPrecision(6, 2);

        modelBuilder.Entity<AttendanceSheet>()
            .HasOne(s => s.Department)
            .WithMany()
            .HasForeignKey(s => s.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AttendanceSheet>()
            .HasOne(s => s.CreatedBy)
            .WithMany()
            .HasForeignKey(s => s.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AttendanceSheet>()
            .HasOne(s => s.ClosedBy)
            .WithMany()
            .HasForeignKey(s => s.ClosedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AttendanceRow>()
            .HasOne(r => r.Sheet)
            .WithMany(s => s.Rows)
            .HasForeignKey(r => r.SheetId)
            .OnDelete(DeleteBehavior.Cascade);

        // A person appears once per sheet. (Rows typed before rows became
        // users have no UserId and aren't constrained.)
        modelBuilder.Entity<AttendanceRow>().HasIndex(r => new { r.SheetId, r.UserId }).IsUnique().HasFilter("[UserId] IS NOT NULL");

        modelBuilder.Entity<AttendanceRow>()
            .HasOne(r => r.User)
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // A blank day is no row, so (row, day) is the whole identity.
        modelBuilder.Entity<AttendanceEntry>().HasKey(e => new { e.RowId, e.Day });

        modelBuilder.Entity<AttendanceEntry>()
            .HasOne(e => e.Row)
            .WithMany(r => r.Entries)
            .HasForeignKey(e => e.RowId)
            .OnDelete(DeleteBehavior.Cascade);

        // Codes are retired with IsActive, never deleted from under a day.
        modelBuilder.Entity<AttendanceEntry>()
            .HasOne(e => e.Code)
            .WithMany()
            .HasForeignKey(e => e.CodeId)
            .OnDelete(DeleteBehavior.Restrict);

        // ---------- Security: car checks ----------

        modelBuilder.Entity<SecurityCar>().HasIndex(c => c.Name).IsUnique();

        // One sheet per car per month, against a double-click race.
        modelBuilder.Entity<CarCheckSheet>().HasIndex(s => new { s.CarId, s.Year, s.Month }).IsUnique();

        // Cars are retired with IsActive, never deleted from under a sheet.
        modelBuilder.Entity<CarCheckSheet>()
            .HasOne(s => s.Car)
            .WithMany(c => c.Sheets)
            .HasForeignKey(s => s.CarId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CarCheckSheet>()
            .HasOne(s => s.CreatedBy)
            .WithMany()
            .HasForeignKey(s => s.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CarCheckSheet>()
            .HasOne(s => s.ClosedBy)
            .WithMany()
            .HasForeignKey(s => s.ClosedById)
            .OnDelete(DeleteBehavior.Restrict);

        // A blank day is no row, so (sheet, day) is the whole identity.
        modelBuilder.Entity<CarCheckDay>().HasKey(d => new { d.SheetId, d.Day });

        modelBuilder.Entity<CarCheckDay>()
            .HasOne(d => d.Sheet)
            .WithMany(s => s.Days)
            .HasForeignKey(d => d.SheetId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<CarCheckDay>()
            .HasOne(d => d.UpdatedBy)
            .WithMany()
            .HasForeignKey(d => d.UpdatedById)
            .OnDelete(DeleteBehavior.Restrict);

        // ---------- Security: movement orders (car trips) ----------

        modelBuilder.Entity<CarTrip>()
            .HasOne(t => t.Car)
            .WithMany()
            .HasForeignKey(t => t.CarId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CarTrip>()
            .HasOne(t => t.Driver)
            .WithMany()
            .HasForeignKey(t => t.DriverId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CarTrip>()
            .HasOne(t => t.LastEditedBy)
            .WithMany()
            .HasForeignKey(t => t.LastEditedById)
            .OnDelete(DeleteBehavior.Restrict);

        // The list (by car or a driver's own, newest first) and the
        // "is this car already out" check.
        modelBuilder.Entity<CarTrip>().HasIndex(t => new { t.CarId, t.DepartedAt });
        modelBuilder.Entity<CarTrip>().HasIndex(t => new { t.DriverId, t.CreatedAt });
        modelBuilder.Entity<CarTrip>().HasIndex(t => t.CreatedAt);

        // Fuel refills: the car and both users are Restrict — a car is
        // retired with IsActive and a user disabled, never deleted out from
        // under its refills. One index serves the per-car log (in order) and
        // every aggregate over it.
        modelBuilder.Entity<FuelRefill>()
            .HasOne(f => f.Car)
            .WithMany()
            .HasForeignKey(f => f.CarId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FuelRefill>()
            .HasOne(f => f.CreatedBy)
            .WithMany()
            .HasForeignKey(f => f.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FuelRefill>()
            .HasOne(f => f.LastEditedBy)
            .WithMany()
            .HasForeignKey(f => f.LastEditedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FuelRefill>().Property(f => f.Amount).HasPrecision(10, 3);
        modelBuilder.Entity<FuelRefill>().Property(f => f.Liters).HasPrecision(8, 2);
        modelBuilder.Entity<FuelRefill>().HasIndex(f => new { f.CarId, f.CreatedAt });

        // ---------- AI team ----------

        // Users are Restrict (disabled, never deleted). Events go with their
        // post. Text columns that hold model output are unbounded; the short
        // ones get lengths so they aren't LOBs.
        modelBuilder.Entity<AiPost>()
            .HasOne(p => p.RequestedBy)
            .WithMany()
            .HasForeignKey(p => p.RequestedById)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiPost>().Property(p => p.Title).HasMaxLength(300);
        modelBuilder.Entity<AiPost>().Property(p => p.Platform).HasMaxLength(40);
        modelBuilder.Entity<AiPost>().Property(p => p.Format).HasMaxLength(40);
        modelBuilder.Entity<AiPost>().Property(p => p.Procedure).HasMaxLength(200);
        modelBuilder.Entity<AiPost>().Property(p => p.Audience).HasMaxLength(400);
        modelBuilder.Entity<AiPost>().Property(p => p.Goal).HasMaxLength(400);
        modelBuilder.Entity<AiPost>().Property(p => p.TopicHint).HasMaxLength(500);
        modelBuilder.Entity<AiPost>().Property(p => p.CallToAction).HasMaxLength(400);
        modelBuilder.Entity<AiPost>().Property(p => p.Hashtags).HasMaxLength(1000);
        modelBuilder.Entity<AiPost>().HasIndex(p => new { p.Status, p.UpdatedAt });
        modelBuilder.Entity<AiPost>().HasIndex(p => new { p.Status, p.ScheduledFor });
        modelBuilder.Entity<AiPost>().Property(p => p.PublishTo).HasMaxLength(20);
        modelBuilder.Entity<AiPost>().Property(p => p.InstagramMediaId).HasMaxLength(100);
        modelBuilder.Entity<AiPost>().Property(p => p.InstagramPermalink).HasMaxLength(500);
        modelBuilder.Entity<AiPost>().Property(p => p.FacebookPostId).HasMaxLength(100);
        modelBuilder.Entity<AiPost>().Property(p => p.FacebookPermalink).HasMaxLength(500);
        modelBuilder.Entity<AiPost>().Property(p => p.PublishError).HasMaxLength(1000);
        modelBuilder.Entity<AiPost>()
            .HasOne(p => p.Template)
            .WithMany()
            .HasForeignKey(p => p.TemplateId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AiTemplate>().Property(t => t.Name).HasMaxLength(100);
        modelBuilder.Entity<AiTemplate>().Property(t => t.Notes).HasMaxLength(1000);
        modelBuilder.Entity<AiTemplate>().Property(t => t.ContentType).HasMaxLength(50);
        modelBuilder.Entity<AiTemplate>().Property(t => t.Prompt).HasMaxLength(4000);
        modelBuilder.Entity<AiTemplate>().HasIndex(t => t.Key).IsUnique();
        modelBuilder.Entity<AiTemplate>()
            .HasOne(t => t.CreatedBy)
            .WithMany()
            .HasForeignKey(t => t.CreatedById)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AiPostImage>()
            .HasOne(i => i.Post)
            .WithMany()
            .HasForeignKey(i => i.PostId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AiPostImage>().HasIndex(i => i.Key).IsUnique();
        modelBuilder.Entity<AiPostImage>().HasIndex(i => i.PostId);
        modelBuilder.Entity<AiPostImage>().Property(i => i.ContentType).HasMaxLength(50);
        modelBuilder.Entity<AiPostImage>().Property(i => i.Prompt).HasMaxLength(4000);

        modelBuilder.Entity<AiPostEvent>()
            .HasOne(e => e.Post)
            .WithMany(p => p.Events)
            .HasForeignKey(e => e.PostId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AiPostEvent>()
            .HasOne(e => e.Actor)
            .WithMany()
            .HasForeignKey(e => e.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AiAnalysis>()
            .HasOne(a => a.CreatedBy)
            .WithMany()
            .HasForeignKey(a => a.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AiUsage>().Property(u => u.Model).HasMaxLength(60);
        modelBuilder.Entity<AiUsage>().Property(u => u.Task).HasMaxLength(40);
        modelBuilder.Entity<AiUsage>().Property(u => u.CostUsd).HasPrecision(12, 6);
        modelBuilder.Entity<AiUsage>().HasIndex(u => u.CreatedAt);

        modelBuilder.Entity<AiPost>()
            .HasOne(p => p.Run)
            .WithMany()
            .HasForeignKey(p => p.RunId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AiAnalysis>().HasIndex(a => new { a.Kind, a.Id });

        modelBuilder.Entity<AiAnalysisMessage>()
            .HasOne(m => m.Analysis).WithMany().HasForeignKey(m => m.AnalysisId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AiAnalysisMessage>()
            .HasOne(m => m.Actor).WithMany().HasForeignKey(m => m.ActorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiAnalysisMessage>().HasIndex(m => new { m.AnalysisId, m.Id });

        modelBuilder.Entity<AiDecision>().Property(d => d.Text).HasMaxLength(500);
        modelBuilder.Entity<AiDecision>()
            .HasOne(d => d.Analysis).WithMany().HasForeignKey(d => d.AnalysisId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<AiDecision>()
            .HasOne(d => d.CreatedBy).WithMany().HasForeignKey(d => d.CreatedById).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiDecision>().HasIndex(d => d.IsActive);

        modelBuilder.Entity<AiCompetitor>().Property(c => c.Name).HasMaxLength(200);
        modelBuilder.Entity<AiCompetitor>().Property(c => c.InstagramUsername).HasMaxLength(100);
        modelBuilder.Entity<AiCompetitor>().Property(c => c.FacebookUrl).HasMaxLength(300);
        modelBuilder.Entity<AiCompetitor>().Property(c => c.Website).HasMaxLength(300);
        modelBuilder.Entity<AiCompetitor>().Property(c => c.Notes).HasMaxLength(1000);
        modelBuilder.Entity<AiCompetitor>().HasIndex(c => c.Name).IsUnique();
        modelBuilder.Entity<AiCompetitor>().Property(c => c.FoundReason).HasMaxLength(500);

        // One scheduled run per kind per day: the claim that keeps two app
        // instances (blue/green overlap) from both running the morning cycle.
        modelBuilder.Entity<AiRun>()
            .HasIndex(r => new { r.Kind, r.Day })
            .IsUnique()
            .HasFilter("[IsScheduled] = 1");
        modelBuilder.Entity<AiRun>().HasIndex(r => new { r.Kind, r.Id });
        modelBuilder.Entity<AiRun>().HasIndex(r => r.PostId);
        modelBuilder.Entity<AiRun>().Property(r => r.Day).HasColumnType("date");
        modelBuilder.Entity<AiRun>().Property(r => r.Step).HasMaxLength(40);
        modelBuilder.Entity<AiRun>().Property(r => r.Error).HasMaxLength(1000);
        modelBuilder.Entity<AiRun>()
            .HasOne(r => r.TriggeredBy)
            .WithMany()
            .HasForeignKey(r => r.TriggeredById)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiRun>()
            .HasOne(r => r.Analysis)
            .WithMany()
            .HasForeignKey(r => r.AnalysisId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AiTeamSettings>().Property(s => s.Id).ValueGeneratedNever();
        modelBuilder.Entity<AiTeamSettings>().Property(s => s.MonthlyBudgetUsd).HasPrecision(8, 2);
        modelBuilder.Entity<AiTeamSettings>().Property(s => s.ChatbotUserName).HasMaxLength(256);
        modelBuilder.Entity<AiTeamSettings>().Property(s => s.BrandPrimary).HasMaxLength(7).HasDefaultValue("#00557A");
        modelBuilder.Entity<AiTeamSettings>().Property(s => s.BrandSecondary).HasMaxLength(7).HasDefaultValue("#1B9BD7");
        modelBuilder.Entity<AiTeamSettings>().Property(s => s.BrandAccent).HasMaxLength(7).HasDefaultValue("#F6EFE8");
        modelBuilder.Entity<AiTeamSettings>().Property(s => s.BrandGuide).HasMaxLength(2000).HasDefaultValue(AlAmalBusiness.Domain.Models.AiTeam.AiTeamSettings.DefaultBrandGuide);

        // ---------- Tickets ----------

        // Restrict on every lookup, user and department: each is retired with
        // IsActive (or disabled, for a user), never deleted out from under the
        // tickets that point at it.
        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Category)
            .WithMany()
            .HasForeignKey(t => t.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Procedure)
            .WithMany()
            .HasForeignKey(t => t.ProcedureId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.CreatedBy)
            .WithMany()
            .HasForeignKey(t => t.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.AssignedTo)
            .WithMany()
            .HasForeignKey(t => t.AssignedToId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.Department)
            .WithMany()
            .HasForeignKey(t => t.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        // One per list: the queue filters on Status and sorts by CreatedDate,
        // created-by-me filters on the creator, and the queue is split on
        // IsInsurance (the desk's side vs. everyone else's) and narrowed by
        // DepartmentId for a manager's view. Without them each COUNT and page
        // is a full scan + sort, same reasoning as the appointment indexes.
        modelBuilder.Entity<Ticket>().HasIndex(t => new { t.Status, t.CreatedDate });
        modelBuilder.Entity<Ticket>().HasIndex(t => new { t.CreatedById, t.CreatedDate });
        modelBuilder.Entity<Ticket>().HasIndex(t => new { t.AssignedToId, t.CreatedDate });
        modelBuilder.Entity<Ticket>().HasIndex(t => new { t.IsInsurance, t.Status, t.CreatedDate });
        modelBuilder.Entity<Ticket>().HasIndex(t => new { t.DepartmentId, t.CreatedDate });

        // Bounded so the searched Title isn't an nvarchar(max) LOB; the caps
        // match what CreateTicketDTO accepts.
        modelBuilder.Entity<Ticket>().Property(t => t.Title).HasMaxLength(200);
        modelBuilder.Entity<Ticket>().Property(t => t.Name).HasMaxLength(200);
        modelBuilder.Entity<Ticket>().Property(t => t.PatientId).HasMaxLength(64);
        modelBuilder.Entity<Ticket>().Property(t => t.SourceUrl).HasMaxLength(1000);
        modelBuilder.Entity<Ticket>().Property(t => t.Resolution).HasMaxLength(2000);
        // 4000 since 2026-09-20, up from 2000: the reason now carries what the
        // description used to (the CertaCure extension's delete list) with the
        // raiser's own words after it, so the two old limits have to fit in
        // this one column.
        modelBuilder.Entity<Ticket>().Property(t => t.Reason).HasMaxLength(4000);

        modelBuilder.Entity<TicketHistory>()
            .HasOne(h => h.Ticket)
            .WithMany()
            .HasForeignKey(h => h.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<TicketHistory>()
            .HasOne(h => h.Actor)
            .WithMany()
            .HasForeignKey(h => h.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        // The timeline is always read as one ticket's entries in order.
        modelBuilder.Entity<TicketHistory>().HasIndex(h => new { h.TicketId, h.CreatedAt });
        modelBuilder.Entity<TicketHistory>().Property(h => h.Note).HasMaxLength(2000);

        // Unique names back the services' own duplicate checks against a race.
        modelBuilder.Entity<TicketCategory>().Property(c => c.Name).HasMaxLength(200);
        modelBuilder.Entity<TicketCategory>().HasIndex(c => c.Name).IsUnique();
        modelBuilder.Entity<TicketProcedure>().Property(p => p.Name).HasMaxLength(200);
        modelBuilder.Entity<TicketProcedure>().HasIndex(p => p.Name).IsUnique();
        modelBuilder.Entity<TicketInvoiceLocation>().Property(l => l.Name).HasMaxLength(200);
        modelBuilder.Entity<TicketInvoiceLocation>().HasIndex(l => l.Name).IsUnique();

        // Retired with IsActive, never deleted out from under a ticket.
        modelBuilder.Entity<Ticket>()
            .HasOne(t => t.InvoiceLocation)
            .WithMany()
            .HasForeignKey(t => t.InvoiceLocationId)
            .OnDelete(DeleteBehavior.Restrict);

        // ---------- Maintenance tickets ----------

        // Same Restrict reasoning as Ticket: users are disabled and
        // departments retired, never deleted out from under a request.
        modelBuilder.Entity<MaintenanceTicket>()
            .HasOne(t => t.CreatedBy)
            .WithMany()
            .HasForeignKey(t => t.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MaintenanceTicket>()
            .HasOne(t => t.AssignedTo)
            .WithMany()
            .HasForeignKey(t => t.AssignedToId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MaintenanceTicket>()
            .HasOne(t => t.Department)
            .WithMany()
            .HasForeignKey(t => t.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        // The queue filters on Status, created-by-me on the creator, Mine on
        // the closer — each sorted by CreatedDate.
        modelBuilder.Entity<MaintenanceTicket>().HasIndex(t => new { t.Status, t.CreatedDate });
        modelBuilder.Entity<MaintenanceTicket>().HasIndex(t => new { t.CreatedById, t.CreatedDate });
        modelBuilder.Entity<MaintenanceTicket>().HasIndex(t => new { t.AssignedToId, t.CreatedDate });

        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.Title).HasMaxLength(200);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.Location).HasMaxLength(200);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.Details).HasMaxLength(4000);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.Resolution).HasMaxLength(2000);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.RequesterName).HasMaxLength(100);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.RequesterPhone).HasMaxLength(32);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.SubmittedFromIp).HasMaxLength(64);
        modelBuilder.Entity<MaintenanceTicket>().Property(t => t.UserAgent).HasMaxLength(400);

        modelBuilder.Entity<MaintenanceTicketHistory>()
            .HasOne(h => h.Ticket)
            .WithMany()
            .HasForeignKey(h => h.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MaintenanceTicketHistory>()
            .HasOne(h => h.Actor)
            .WithMany()
            .HasForeignKey(h => h.ActorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MaintenanceTicketHistory>().HasIndex(h => new { h.TicketId, h.CreatedAt });
        modelBuilder.Entity<MaintenanceTicketHistory>().Property(h => h.Note).HasMaxLength(2000);

    }
    }

 