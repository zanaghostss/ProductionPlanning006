using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ProductionPlanning006
{
    public class DemandData
    {
        [LoadColumn(0)] public float Period { get; set; }
        [LoadColumn(1)] public float WorkingDays { get; set; }
        [LoadColumn(2)] public float Demand { get; set; }
    }

    public class DemandPrediction
    {
        [ColumnName("Score")] public float ForecastedDemand { get; set; }
    }

    public class ModelMetrics
    {
        public double RSquared { get; set; }
        public double RootMeanSquaredError { get; set; }
    }

    public class DemandForecastingService
    {
        private MLContext _mlContext;
        private ITransformer _model;

        public DemandForecastingService()
        {
            _mlContext = new MLContext(seed: 0);
        }

        public ModelMetrics TrainModel(List<PeriodInput> historicalData)
        {
            var dataList = historicalData.Select(x => new DemandData
            {
                Period = (float)x.Period,
                WorkingDays = (float)x.WorkingDays,
                Demand = (float)x.DemandManHours
            }).ToList();

            IDataView dataView = _mlContext.Data.LoadFromEnumerable(dataList);

            var pipeline = _mlContext.Transforms.CopyColumns(outputColumnName: "Label", inputColumnName: "Demand")
                .Append(_mlContext.Transforms.Concatenate("Features", "Period", "WorkingDays"))
                .Append(_mlContext.Transforms.NormalizeMinMax("Features"))
                .Append(_mlContext.Regression.Trainers.Sdca(labelColumnName: "Label", featureColumnName: "Features", maximumNumberOfIterations: 2000));

            _model = pipeline.Fit(dataView);

            var predictions = _model.Transform(dataView);
            var metrics = _mlContext.Regression.Evaluate(predictions, labelColumnName: "Label", scoreColumnName: "Score");

            return new ModelMetrics { RSquared = metrics.RSquared, RootMeanSquaredError = metrics.RootMeanSquaredError };
        }

        public double Predict(int period, int workingDays)
        {
            if (_model == null) return 0;
            var predictionEngine = _mlContext.Model.CreatePredictionEngine<DemandData, DemandPrediction>(_model);
            var input = new DemandData { Period = (float)period, WorkingDays = (float)workingDays };
            var result = predictionEngine.Predict(input).ForecastedDemand;
            return Math.Max(0, Math.Round(result, 0));
        }
    }
}