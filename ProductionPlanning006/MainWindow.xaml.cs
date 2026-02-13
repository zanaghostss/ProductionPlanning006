using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace ProductionPlanning006
{
    // کلاس نتایج دوره‌ای
    public class PeriodResult
    {
        public int Period { get; set; }
        public double Demand { get; set; }
        public double Production { get; set; }
        public double Workforce { get; set; }
        public double Inventory { get; set; }
        public double Hiring { get; set; }
        public double Firing { get; set; }
        public double Overtime { get; set; }
        public double Subcontract { get; set; }
        public double TotalCost { get; set; }
    }

    // کلاس مقایسه (با جزئیات بیشتر برای جدول نهایی)
    public class ComparisonResult
    {
        public string MethodName { get; set; }
        public double TotalCost { get; set; }
        public double TotalHiring { get; set; }
        public double TotalFiring { get; set; }
        public double TotalOvertime { get; set; }
        public double TotalSubcontract { get; set; }
    }

    public class ForecastResultDisplay { public int Period { get; set; } public int WorkingDays { get; set; } public double ForecastedDemand { get; set; } }

    public partial class MainWindow : Window
    {
        private ProductionContext _context;
        public ObservableCollection<PeriodInput> InputData { get; set; }
        private int _currentProjectId = 0;

        double hourlyRate, directCostPct, holdingRateYearly, hiringCostPerPerson, firingCostPerPerson, overtimePremium, shortageCostUnit;
        double maxHiring, maxOvertimeDays, subcontractCap, initialWorkers;
        const int HoursPerDay = 8;

        public MainWindow()
        {
            InitializeComponent();
            try { _context = new ProductionContext(); }
            catch (Exception ex) { MessageBox.Show("خطا در اتصال به دیتابیس: " + ex.Message); }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _context.Database.EnsureCreated();
                RefreshProjectsList();
                BtnNewProject_Click(null, null);
            }
            catch (Exception ex) { MessageBox.Show("خطا در بارگذاری اولیه: " + ex.Message); }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e) => _context?.Dispose();

        // ---------------- مدیریت پروژه ----------------
        private void RefreshProjectsList() => dgProjects.ItemsSource = _context.Projects.OrderByDescending(p => p.CreatedDate).ToList();

        private void BtnNewProject_Click(object sender, RoutedEventArgs e)
        {
            _currentProjectId = 0;
            txtProjectName.Text = "پروژه جدید";
            txtCurrentProjectId.Text = "(ذخیره نشده)";
            InputData = new ObservableCollection<PeriodInput>(GetDefaultInputs());
            dgDemandData.ItemsSource = InputData;
            FillSettingsUI(GetDefaultSettings());
            MainTabControl.SelectedIndex = 1;
            ClearResults();
        }

        private void ClearResults()
        {
            dgLevel.ItemsSource = null; dgChase.ItemsSource = null; dgForecast.ItemsSource = null;
            dgTrial.ItemsSource = null; dgLeveling.ItemsSource = null; dgSmartML.ItemsSource = null;
        }

        private void BtnLoadProject_Click(object sender, RoutedEventArgs e)
        {
            if (dgProjects.SelectedItem is Project selectedProject)
            {
                try
                {
                    _currentProjectId = selectedProject.Id;
                    txtProjectName.Text = selectedProject.ProjectName;
                    txtCurrentProjectId.Text = $"(شناسه: {_currentProjectId})";

                    InputData = new ObservableCollection<PeriodInput>(_context.PeriodInputs.Where(p => p.ProjectId == _currentProjectId).ToList());
                    dgDemandData.ItemsSource = InputData;
                    var s = _context.AppSettings.FirstOrDefault(x => x.ProjectId == _currentProjectId);
                    if (s != null) FillSettingsUI(s);

                    MessageBox.Show($"پروژه '{selectedProject.ProjectName}' بارگذاری شد.");
                    MainTabControl.SelectedIndex = 1;
                }
                catch (Exception ex) { MessageBox.Show("خطا در بارگذاری پروژه: " + ex.Message); }
            }
        }

        private void BtnSaveAndCalculate_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtProjectName.Text)) { MessageBox.Show("نام پروژه الزامی است."); return; }
            try
            {
                SaveProjectToDb();
                RefreshProjectsList();
                PerformCalculations();
                MessageBox.Show("محاسبات تمامی روش‌ها انجام شد و جزئیات به‌روزرسانی گردید.");
            }
            catch (Exception ex) { MessageBox.Show("خطا در ذخیره‌سازی: " + ex.Message); }
        }

        private void SaveProjectToDb()
        {
            Project p; AppSetting s;
            if (_currentProjectId == 0)
            {
                p = new Project { ProjectName = txtProjectName.Text }; _context.Projects.Add(p); _context.SaveChanges();
                _currentProjectId = p.Id; txtCurrentProjectId.Text = $"(شناسه: {_currentProjectId})";
                s = new AppSetting { ProjectId = _currentProjectId }; _context.AppSettings.Add(s);
            }
            else
            {
                p = _context.Projects.Find(_currentProjectId); p.ProjectName = txtProjectName.Text;
                s = _context.AppSettings.FirstOrDefault(x => x.ProjectId == _currentProjectId);
                var olds = _context.PeriodInputs.Where(x => x.ProjectId == _currentProjectId); _context.PeriodInputs.RemoveRange(olds);
            }
            foreach (var item in InputData) { item.Id = 0; item.ProjectId = _currentProjectId; _context.PeriodInputs.Add(item); }
            UpdateSettingsFromUI(s); _context.SaveChanges();
        }

        // ================== محاسبات اصلی + تولید جزئیات برای مقایسه ==================
        private void PerformCalculations()
        {
            ReadParametersForLogic();

            // 1. تثبیت (Level)
            var level = CalculateLevelStrategy();
            dgLevel.ItemsSource = level;

            // 2. برآورده کردن (Chase)
            var chase = CalculateChaseStrategy();
            dgChase.ItemsSource = chase;

            // 3. ترسیمی
            DrawGraphicalMethod(level);

            // 4. آزمون و خطا
            BtnTestScenario_Click(); // پر کردن dgTrial
            var trial = dgTrial.ItemsSource as List<PeriodResult>;

            // 5. تعدیل نیرو (Hybrid)
            var leveling = CalculateWorkforceLeveling();
            dgLeveling.ItemsSource = leveling;

            // 6. استراتژی هوشمند ML.NET
            List<PeriodResult> mlResults = new List<PeriodResult>();
            try
            {
                var mlService = new DemandForecastingService();
                mlService.TrainModel(InputData.ToList());
                mlResults = CalculateSmartMLStrategy(mlService);

                // *** اتصال به گرید جدید ***
                dgSmartML.ItemsSource = mlResults;
            }
            catch { /* Ignore ML error for main flow */ }

            // 7. ساخت لیست مقایسه با جزئیات کامل
            var comps = new List<ComparisonResult>();

            // تابع کمکی برای ساخت ردیف مقایسه
            ComparisonResult CreateComp(string name, List<PeriodResult> results)
            {
                if (results == null) return new ComparisonResult { MethodName = name };
                return new ComparisonResult
                {
                    MethodName = name,
                    TotalCost = results.Sum(x => x.TotalCost),
                    TotalHiring = results.Sum(x => x.Hiring),
                    TotalFiring = results.Sum(x => x.Firing),
                    TotalOvertime = results.Sum(x => x.Overtime),
                    TotalSubcontract = results.Sum(x => x.Subcontract)
                };
            }

            comps.Add(CreateComp("تثبیت (Level)", level));
            comps.Add(CreateComp("برآورده کردن (Chase)", chase));
            comps.Add(CreateComp("تعدیل (Hybrid)", leveling));
            comps.Add(CreateComp("آزمون و خطا", trial));

            if (mlResults.Count > 0)
                comps.Add(CreateComp("استراتژی هوشمند (ML.NET)", mlResults));

            // مرتب‌سازی بر اساس هزینه
            comps = comps.OrderBy(c => c.TotalCost).ToList();

            dgComparison.ItemsSource = comps;
            DrawComparisonChart(comps);
        }

        // --- استراتژی هوشمند نهایی: جستجوی فراگیر ---
        private List<PeriodResult> CalculateSmartMLStrategy(DemandForecastingService service)
        {
            var predictions = new List<double>();
            foreach (var item in InputData) predictions.Add(service.Predict(item.Period, item.WorkingDays));

            double minTotalCost = double.MaxValue;
            int bestWorkforce = (int)initialWorkers;

            // جستجوی بهینه (از 200 تا 600 نفر)
            for (int w = 200; w <= 600; w++)
            {
                double cost = SimulateCostForWorkforce(w, predictions);
                if (cost < minTotalCost) { minTotalCost = cost; bestWorkforce = w; }
            }

            // اجرای نهایی با بهترین عدد
            var res = new List<PeriodResult>();
            double curW = initialWorkers;
            double inventory = 0;

            for (int i = 0; i < InputData.Count; i++)
            {
                var d = InputData[i];
                var r = new PeriodResult { Period = d.Period, Demand = d.DemandManHours };

                if (i == 0)
                {
                    if (bestWorkforce > curW) r.Hiring = bestWorkforce - curW;
                    else r.Firing = curW - bestWorkforce;
                    curW = bestWorkforce;
                }
                r.Workforce = curW;
                r.Production = curW * d.WorkingDays * HoursPerDay;

                double balance = inventory + r.Production - d.DemandManHours;
                if (balance >= 0) r.Inventory = balance;
                else
                {
                    double shortage = Math.Abs(balance);
                    double maxOT = curW * maxOvertimeDays * HoursPerDay;
                    r.Overtime = Math.Min(shortage, maxOT);
                    shortage -= r.Overtime;
                    if (shortage > 0) { r.Subcontract = Math.Min(shortage, subcontractCap); shortage -= r.Subcontract; }
                    if (shortage > 0) r.Inventory = -shortage;
                }

                inventory = r.Inventory;
                r.TotalCost = CalcCost(r, d.WorkingDays, i == 0);
                res.Add(r);
            }
            return res;
        }

        private double SimulateCostForWorkforce(int workforce, List<double> forecastedDemands)
        {
            double totalCost = 0, inventory = 0, curW = initialWorkers;
            if (workforce > curW) totalCost += (workforce - curW) * hiringCostPerPerson;
            else totalCost += (curW - workforce) * firingCostPerPerson;

            for (int i = 0; i < InputData.Count; i++)
            {
                double demand = forecastedDemands[i];
                double prod = workforce * InputData[i].WorkingDays * HoursPerDay;
                double bal = inventory + prod - demand;
                double otUsed = 0, subUsed = 0, holdCost = 0, shortCost = 0;

                if (bal >= 0) holdCost = (bal * hourlyRate * (1 + directCostPct) * holdingRateYearly / 12);
                else
                {
                    double sh = Math.Abs(bal);
                    double maxOT = workforce * maxOvertimeDays * HoursPerDay;
                    otUsed = Math.Min(sh, maxOT); sh -= otUsed;
                    if (sh > 0) { subUsed = Math.Min(sh, subcontractCap); sh -= subUsed; }
                    if (sh > 0) shortCost = sh * shortageCostUnit;
                }
                inventory = (bal >= 0) ? bal : -Math.Abs(bal);

                double labor = prod * hourlyRate;
                double mat = labor * directCostPct;
                double ot = otUsed * hourlyRate * (1 + overtimePremium);
                double sub = subUsed * hourlyRate * 5;
                totalCost += labor + mat + ot + sub + holdCost + shortCost;
            }
            return totalCost;
        }

        // ---------------- ML.NET ----------------
        private void BtnTrainML_Click(object sender, RoutedEventArgs e)
        {
            if (InputData.Count == 0) return;
            try
            {
                var service = new DemandForecastingService();
                var metrics = service.TrainModel(InputData.ToList());
                txtR2.Text = $"{metrics.RSquared:P2}";
                txtRMSE.Text = $"{metrics.RootMeanSquaredError:N0}";

                int lastPeriod = InputData.Max(x => x.Period);
                var forecastList = new List<ForecastResultDisplay>();
                int estWorkingDays = (int)InputData.Average(x => x.WorkingDays);

                for (int i = 1; i <= 6; i++)
                {
                    int nextPeriod = lastPeriod + i;
                    double pred = service.Predict(nextPeriod, estWorkingDays);
                    forecastList.Add(new ForecastResultDisplay { Period = nextPeriod, WorkingDays = estWorkingDays, ForecastedDemand = pred });
                }
                dgForecast.ItemsSource = forecastList;
                DrawMLAnalysisChart(service);
            }
            catch (Exception ex) { MessageBox.Show($"خطا در هوش مصنوعی: {ex.Message}"); }
        }

        private void DrawMLAnalysisChart(DemandForecastingService service)
        {
            var model = new PlotModel { Title = "تطبیق مدل" };
            var act = new LineSeries { Title = "واقعی", Color = OxyColors.Blue, MarkerType = MarkerType.Circle };
            var pred = new LineSeries { Title = "مدل", Color = OxyColors.Red, MarkerType = MarkerType.Square, LineStyle = LineStyle.Dash };
            foreach (var item in InputData)
            {
                act.Points.Add(new DataPoint(item.Period, item.DemandManHours));
                pred.Points.Add(new DataPoint(item.Period, service.Predict(item.Period, item.WorkingDays)));
            }
            model.Series.Add(act); model.Series.Add(pred);
            plotMLAnalysis.Model = model;
        }

        // ---------------- توابع محاسباتی ----------------
        private List<PeriodResult> CalculateLevelStrategy()
        {
            var res = new List<PeriodResult>();
            double totD = InputData.Sum(x => x.DemandManHours), totDays = InputData.Sum(x => x.WorkingDays);
            double constW = Math.Ceiling(totD / (totDays * HoursPerDay));
            double curW = initialWorkers, inv = 0;
            for (int i = 0; i < InputData.Count; i++)
            {
                var d = InputData[i]; var r = new PeriodResult { Period = d.Period, Demand = d.DemandManHours };
                if (i == 0) { if (constW > curW) r.Hiring = constW - curW; else r.Firing = curW - constW; curW = constW; }
                r.Workforce = curW; r.Production = curW * d.WorkingDays * HoursPerDay;
                r.Inventory = inv + r.Production - d.DemandManHours; inv = r.Inventory;
                r.TotalCost = CalcCost(r, d.WorkingDays, i == 0); res.Add(r);
            }
            return res;
        }
        private List<PeriodResult> CalculateChaseStrategy()
        {
            var res = new List<PeriodResult>(); double curW = initialWorkers;
            foreach (var d in InputData)
            {
                var r = new PeriodResult { Period = d.Period, Demand = d.DemandManHours };
                double req = Math.Ceiling(d.DemandManHours / (d.WorkingDays * HoursPerDay));
                if (req > curW) r.Hiring = req - curW; else r.Firing = curW - req;
                curW = req; r.Workforce = curW; r.Production = d.DemandManHours;
                r.TotalCost = CalcCost(r, d.WorkingDays, true); res.Add(r);
            }
            return res;
        }
        private void BtnTestScenario_Click()
        {
            if (!double.TryParse(txtTrialWorkers.Text, out double w)) w = initialWorkers;
            var res = new List<PeriodResult>(); double inv = 0;
            double initHF = (w > initialWorkers) ? (w - initialWorkers) * hiringCostPerPerson : (initialWorkers - w) * firingCostPerPerson;
            for (int i = 0; i < InputData.Count; i++)
            {
                var d = InputData[i]; var r = new PeriodResult { Period = d.Period, Demand = d.DemandManHours, Workforce = w };
                double cap = w * d.WorkingDays * HoursPerDay; r.Production = cap;
                double bal = inv + cap - d.DemandManHours;
                if (bal >= 0) r.Inventory = bal;
                else
                {
                    double sh = Math.Abs(bal), maxOT = w * maxOvertimeDays * HoursPerDay;
                    r.Overtime = Math.Min(sh, maxOT); sh -= r.Overtime;
                    if (sh > 0) { r.Subcontract = Math.Min(sh, subcontractCap); sh -= r.Subcontract; }
                    r.Inventory = -sh;
                }
                inv = r.Inventory;
                double cost = CalcCost(r, d.WorkingDays, false); if (i == 0) cost += initHF;
                r.TotalCost = cost; res.Add(r);
            }
            dgTrial.ItemsSource = res;
        }
        private List<PeriodResult> CalculateWorkforceLeveling()
        {
            var res = new List<PeriodResult>(); double curW = initialWorkers, inv = 0;
            foreach (var d in InputData)
            {
                var r = new PeriodResult { Period = d.Period, Demand = d.DemandManHours };
                double net = d.DemandManHours - inv, req = Math.Ceiling(net / (d.WorkingDays * HoursPerDay));
                if (req < 0) req = 0;
                if (req - curW > maxHiring) req = curW + maxHiring;
                if (req > curW) r.Hiring = req - curW; else r.Firing = curW - req;
                curW = req; r.Workforce = curW; r.Production = curW * d.WorkingDays * HoursPerDay;
                r.Inventory = inv + r.Production - d.DemandManHours; inv = r.Inventory;
                r.TotalCost = CalcCost(r, d.WorkingDays, true); res.Add(r);
            }
            return res;
        }
        private double CalcCost(PeriodResult r, int days, bool includeHF)
        {
            double labor = r.Production * hourlyRate;
            double mat = labor * directCostPct;
            double h = includeHF ? r.Hiring * hiringCostPerPerson : 0;
            double f = includeHF ? r.Firing * firingCostPerPerson : 0;
            double ot = r.Overtime * hourlyRate * (1 + overtimePremium);
            double sub = r.Subcontract * hourlyRate * 5;
            double unitVal = hourlyRate * (1 + directCostPct);
            double hold = (r.Inventory > 0) ? r.Inventory * unitVal * holdingRateYearly / 12 : 0;
            double sh = (r.Inventory < 0) ? Math.Abs(r.Inventory) * shortageCostUnit : 0;
            return labor + mat + h + f + ot + sub + hold + sh;
        }

        private void DrawGraphicalMethod(List<PeriodResult> levelData)
        {
            var model = new PlotModel { Title = "تجمعی" };
            var dS = new LineSeries { Title = "تقاضا", Color = OxyColors.Red }; var pS = new LineSeries { Title = "تولید", Color = OxyColors.Blue };
            double cD = 0, cP = 0;
            for (int i = 0; i < InputData.Count; i++)
            {
                cD += InputData[i].DemandManHours; if (i < levelData.Count) cP += levelData[i].Production;
                dS.Points.Add(new DataPoint(i + 1, cD)); pS.Points.Add(new DataPoint(i + 1, cP));
            }
            model.Series.Add(dS); model.Series.Add(pS); plotGraphical.Model = model;
        }
        private void DrawComparisonChart(List<ComparisonResult> comps)
        {
            var m = new PlotModel { Title = "هزینه‌ها" };
            var b = new BarSeries { LabelPlacement = LabelPlacement.Inside, LabelFormatString = "{0:N0}" };
            foreach (var c in comps) b.Items.Add(new BarItem { Value = c.TotalCost });
            var cat = new CategoryAxis { Position = AxisPosition.Left };
            foreach (var c in comps) cat.Labels.Add(c.MethodName);
            m.Series.Add(b); m.Axes.Add(cat); m.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom });
            plotComparison.Model = m;
        }

        private List<PeriodInput> GetDefaultInputs()
        {
            return new List<PeriodInput>{
                new PeriodInput{Period=1, MonthName="مهر", WorkingDays=23, DemandManHours=60000},
                new PeriodInput{Period=2, MonthName="آبان", WorkingDays=24, DemandManHours=63000},
                new PeriodInput{Period=3, MonthName="آذر", WorkingDays=20, DemandManHours=70000},
                new PeriodInput{Period=4, MonthName="دی", WorkingDays=23, DemandManHours=71500},
                new PeriodInput{Period=5, MonthName="بهمن", WorkingDays=20, DemandManHours=76500},
                new PeriodInput{Period=6, MonthName="اسفند", WorkingDays=22, DemandManHours=80650},
                new PeriodInput{Period=7, MonthName="فروردین", WorkingDays=15, DemandManHours=84800},
                new PeriodInput{Period=8, MonthName="اردیبهشت", WorkingDays=21, DemandManHours=88950},
                new PeriodInput{Period=9, MonthName="خرداد", WorkingDays=20, DemandManHours=93100},
                new PeriodInput{Period=10, MonthName="تیر", WorkingDays=24, DemandManHours=97250},
                new PeriodInput{Period=11, MonthName="مرداد", WorkingDays=25, DemandManHours=101400},
                new PeriodInput{Period=12, MonthName="شهریور", WorkingDays=20, DemandManHours=105550}
            };
        }
        private AppSetting GetDefaultSettings() => new AppSetting { MaxHiring = 15, MaxOvertimeDays = 4, SubcontractCap = 4000, InitialWorkers = 400, LaborCostPerHour = 100, DirectCostPercent = 20, HoldingCostYearlyPercent = 20, HiringCost = 800000, FiringCost = 700000, OvertimePremium = 40, ShortageCost = 1.65 };
        private void FillSettingsUI(AppSetting s) { txtMaxHiring.Text = s.MaxHiring.ToString(); txtMaxOvertimeDays.Text = s.MaxOvertimeDays.ToString(); txtSubcontractCap.Text = s.SubcontractCap.ToString(); txtInitialWorkers.Text = s.InitialWorkers.ToString(); txtLaborCostPerHour.Text = s.LaborCostPerHour.ToString(); txtDirectCostPercent.Text = s.DirectCostPercent.ToString(); txtHoldingCostYearlyPercent.Text = s.HoldingCostYearlyPercent.ToString(); txtHiringCost.Text = s.HiringCost.ToString(); txtFiringCost.Text = s.FiringCost.ToString(); txtOvertimePremium.Text = s.OvertimePremium.ToString(); txtShortageCost.Text = s.ShortageCost.ToString(); }
        private void UpdateSettingsFromUI(AppSetting s) { s.MaxHiring = double.Parse(txtMaxHiring.Text); s.MaxOvertimeDays = double.Parse(txtMaxOvertimeDays.Text); s.SubcontractCap = double.Parse(txtSubcontractCap.Text); s.InitialWorkers = double.Parse(txtInitialWorkers.Text); s.LaborCostPerHour = double.Parse(txtLaborCostPerHour.Text); s.DirectCostPercent = double.Parse(txtDirectCostPercent.Text); s.HoldingCostYearlyPercent = double.Parse(txtHoldingCostYearlyPercent.Text); s.HiringCost = double.Parse(txtHiringCost.Text); s.FiringCost = double.Parse(txtFiringCost.Text); s.OvertimePremium = double.Parse(txtOvertimePremium.Text); s.ShortageCost = double.Parse(txtShortageCost.Text); }
        private void ReadParametersForLogic() { try { maxHiring = double.Parse(txtMaxHiring.Text); maxOvertimeDays = double.Parse(txtMaxOvertimeDays.Text); subcontractCap = double.Parse(txtSubcontractCap.Text); initialWorkers = double.Parse(txtInitialWorkers.Text); hourlyRate = double.Parse(txtLaborCostPerHour.Text); directCostPct = double.Parse(txtDirectCostPercent.Text) / 100.0; holdingRateYearly = double.Parse(txtHoldingCostYearlyPercent.Text) / 100.0; hiringCostPerPerson = double.Parse(txtHiringCost.Text); firingCostPerPerson = double.Parse(txtFiringCost.Text); overtimePremium = double.Parse(txtOvertimePremium.Text) / 100.0; shortageCostUnit = double.Parse(txtShortageCost.Text); } catch { MessageBox.Show("خطا در اعداد"); } }
    }
}