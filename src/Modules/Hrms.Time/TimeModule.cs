using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Time;

public sealed class TimeModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<TimeSettings>(s =>
        {
            s.Property(x => x.Roster).IsJson(-1);
            s.ToTable("Settings", "tm");
            s.HasIndex(x => x.TenantId).IsUnique();
            s.HasOne<Shift>().WithMany().HasForeignKey(x => x.DefaultShiftId).OnDelete(DeleteBehavior.Restrict);
            s.Property(x => x.WeeklyOff).HasMaxLength(100).HasConversion(
                days => string.Join(',', days), text => text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<DayOfWeek>).ToList(),
                new ValueComparer<List<DayOfWeek>>((a, b) => a!.SequenceEqual(b!), days => days.Count, days => days.ToList()));
        });
        model.Entity<Holiday>(h =>
        {
            h.ToTable("Holiday", "tm");
            h.HasIndex(x => new { x.TenantId, x.Date }).IsUnique();
        });
        model.Entity<Shift>(s =>
        {
            s.ToTable("Shift", "tm");
            s.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });
        model.Entity<ShiftAssignment>(a =>
        {
            a.ToTable("ShiftAssignment", "tm");
            a.HasIndex(x => new { x.TenantId, x.EmploymentId, x.From }).IsUnique();
            a.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RosterDay>(r =>
        {
            r.ToTable("RosterDay", "tm");
            r.HasIndex(x => new { x.TenantId, x.EmploymentId, x.Date }).IsUnique();
            r.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ShiftSwap>(s =>
        {
            s.ToTable("ShiftSwap", "tm");
            s.HasIndex(x => new { x.TenantId, x.AskerId });
            s.HasIndex(x => new { x.TenantId, x.PartnerId });
        });
        model.Entity<CompClaim>(c =>
        {
            c.ToTable("CompClaim", "tm");
            c.HasIndex(x => new { x.TenantId, x.EmploymentId, x.Date }).IsUnique();
            c.HasIndex(x => new { x.TenantId, x.RequestId });
            c.Property(x => x.ApprovedDays).HasPrecision(3, 1);
        });
        model.Entity<WorkSite>().ToTable("WorkSite", "tm");
        model.Entity<ClockDevice>(d =>
        {
            d.ToTable("ClockDevice", "tm");
            d.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });
        model.Entity<Punch>(p =>
        {
            p.ToTable("Punch", "tm");
            p.HasIndex(x => new { x.TenantId, x.EmploymentId, x.At }).IsUnique();
        });
        model.Entity<PunchPhoto>(p =>
        {
            p.ToTable("PunchPhoto", "tm");
            p.HasIndex(x => new { x.TenantId, x.EmploymentId, x.At });
            p.HasIndex(x => new { x.TenantId, x.At });
        });
        model.Entity<DayCorrection>(c =>
        {
            c.ToTable("DayCorrection", "tm");
            c.HasIndex(x => new { x.TenantId, x.EmploymentId, x.Date }).IsUnique();
        });
        model.Entity<OvertimeClaim>(c =>
        {
            c.ToTable("OvertimeClaim", "tm");
            c.HasIndex(x => new { x.TenantId, x.EmploymentId, x.Date }).IsUnique();
            c.HasIndex(x => new { x.TenantId, x.RequestId });
        });
        model.Entity<ClosedMonth>(m =>
        {
            m.ToTable("ClosedMonth", "tm");
            m.HasIndex(x => new { x.TenantId, x.Month }).IsUnique();
        });
        model.Entity<Timesheet>(t =>
        {
            t.ToTable("Timesheet", "tm");
            t.HasIndex(x => new { x.TenantId, x.Month, x.EmploymentId }).IsUnique();
            Json(t.Property(x => x.Totals));
        });

        model.Entity<LeaveType>(t =>
        {
            t.ToTable("LeaveType", "tm");
            t.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            t.Ignore(x => x.IsLimited);
            Json(t.Property(x => x.Rules));
        });
        model.Entity<LeaveEntry>(e =>
        {
            e.ToTable("LeaveEntry", "tm");
            e.Property(x => x.Days).HasPrecision(6, 2);
            e.HasIndex(x => new { x.TenantId, x.EmploymentId, x.Year });
            e.HasIndex(x => new { x.TenantId, x.EmploymentId, x.LeaveTypeId, x.Year }).IsUnique().HasDatabaseName("UX_LeaveEntry_CarriedOnce").HasFilter("[Kind] = 'CarryForward'");
            e.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LeaveRequest>(r =>
        {
            r.ToTable("LeaveRequest", "tm");
            r.Property(x => x.Days).HasPrecision(5, 1);
            r.Property(x => x.Reason).HasMaxLength(1000);
            r.Property(x => x.More).IsJson();
            r.Property(x => x.RowVersion).IsRowVersion();
            r.HasIndex(x => new { x.TenantId, x.EmploymentId, x.From });
            r.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<LeaveDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LeaveDocument>().ToTable("LeaveDocument", "tm");
    }

    private static void Json<T>(PropertyBuilder<T> property) where T : class => property.HasMaxLength(4000).HasConversion(
        value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default), json => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Default)!,
        new ValueComparer<T>((a, b) => Equals(a, b), value => value.GetHashCode(), value => value));
}

public static class TimeModule
{
    public static IServiceCollection AddTime(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, TimeModel>()
        .AddScoped<Months>()
        .AddScoped<ITimeFigures, TimeFigures>()
        .AddScoped<LeaveRules>()
        .AddScoped<LeaveService>()
        .AddScoped<AttendanceService>()
        .AddScoped<RosterService>()
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<RosterService>(p, RosterService.SwapType, RosterService.CompType))
        .AddScoped<ISetupSteps, TimeChecks>()
        .AddScoped<IOpenMatters, AskedSwaps>()
        .AddScoped<TimesheetService>()
        .AddScoped<ITimesheets, ClosedTimesheets>()
        .AddScoped<IWorkDays, CompanyDaysOff>()
        .AddScoped<IPayrollSource, EncashedLeave>()
        .AddScoped<IUnusedLeave, LeftOverLeave>()
        .AddScoped<IApprovedChangeHandler, LeaveApprovals>()
        .AddScoped<IApprovedChangeHandler, AttendanceApprovals>()
        .AddScoped<IBackgroundWork, LeaveGrants>()
        .AddScoped<IBackgroundWork, MissingPunches>()
        .AddScoped<IBackgroundWork, OldPhotos>()
        .AddScoped<IAssistantTools, TimeTools>();

    public static void MapTime(this IEndpointRouteBuilder api)
    {
        api.MapGroup("/leave").WithTags("Leave").MapLeave();
        api.MapGroup("/attendance").WithTags("Attendance").MapAttendance();
        api.MapGroup("/time").WithTags("Time setup").MapTimeSetup();
    }

    internal static string Text(string? value) => value?.Trim() is { Length: > 0 and <= 200 } text ? text
        : throw new DomainException("text.invalid", "Enter a name and a code, up to 200 characters.");

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : Text(value);

    internal static (DateOnly From, DateOnly To) MonthOf(DateOnly day) => (new(day.Year, day.Month, 1), new DateOnly(day.Year, day.Month, 1).AddMonths(1).AddDays(-1));
}
