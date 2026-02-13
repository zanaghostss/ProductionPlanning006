using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ProductionPlanning006
{
    public class ProductionContext : DbContext
    {
        public DbSet<Project> Projects { get; set; }
        public DbSet<PeriodInput> PeriodInputs { get; set; }
        public DbSet<AppSetting> AppSettings { get; set; }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlite("Data Source=ProductionData_Final_Detailed.db");
        }
    }

    public class Project
    {
        [Key] public int Id { get; set; }
        public string ProjectName { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public List<PeriodInput> Inputs { get; set; }
        public AppSetting Settings { get; set; }
    }

    public class PeriodInput
    {
        [Key] public int Id { get; set; }
        public int Period { get; set; }
        public string MonthName { get; set; }
        public int WorkingDays { get; set; }
        public double DemandManHours { get; set; }
        public int ProjectId { get; set; }
        [ForeignKey("ProjectId")] public Project Project { get; set; }
    }

    public class AppSetting
    {
        [Key] public int Id { get; set; }
        public double MaxHiring { get; set; }
        public double MaxOvertimeDays { get; set; }
        public double SubcontractCap { get; set; }
        public double InitialWorkers { get; set; }
        public double LaborCostPerHour { get; set; }
        public double DirectCostPercent { get; set; }
        public double HoldingCostYearlyPercent { get; set; }
        public double HiringCost { get; set; }
        public double FiringCost { get; set; }
        public double OvertimePremium { get; set; }
        public double ShortageCost { get; set; }
        public int ProjectId { get; set; }
        [ForeignKey("ProjectId")] public Project Project { get; set; }
    }
}