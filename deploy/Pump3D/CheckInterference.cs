using System.Collections.Generic;
using Inventor;

namespace CflPump3D
{
    public sealed class CheckInterference
    {
        private readonly Application app;
        private readonly TransientBRep transient;
        public CheckInterference(object application)
        {
            app = (Application)application;
            transient = app.TransientBRep;
        }
        private Matrix MatrixFromMm(double[] mm)
        {
            var matrix = app.TransientGeometry.CreateMatrix();
            for (int r = 1; r <= 4; r++)
                for (int c = 1; c <= 4; c++)
                    matrix.Cell[r, c] = mm[(r - 1) * 4 + c - 1] / (r < 4 && c == 4 ? 10 : 1);
            return matrix;
        }
        public SurfaceBody[] Read(string path, double[] mm)
        {
            var options = app.TransientObjects.CreateNameValueMap();
            options.Add("SkipAllUnresolvedFiles", true);
            var doc = (PartDocument)app.Documents.OpenWithOptions(path, options, false);
            try
            {
                var matrix = MatrixFromMm(mm);
                var result = new List<SurfaceBody>();
                foreach (SurfaceBody source in doc.ComponentDefinition.SurfaceBodies)
                {
                    if (!source.IsSolid) continue;
                    var body = transient.Copy(source);
                    transient.Transform(body, matrix);
                    result.Add(body);
                }
                return result.ToArray();
            }
            finally { doc.Close(true); }
        }
        public double Overlap(SurfaceBody[] first, SurfaceBody[] second)
        {
            double volume = 0;
            foreach (var a in first)
                foreach (var b in second)
                {
                    var intersection = transient.Copy(a);
                    transient.DoBoolean(intersection, transient.Copy(b), BooleanTypeEnum.kBooleanTypeIntersect);
                    if (intersection.IsSolid && intersection.Faces.Count > 0)
                        volume += intersection.Volume[0.001] * 1000;
                }
            return volume;
        }

        public double CheckPair(string first, double[] firstPose, string second, double[] secondPose)
        {
            try
            {
                var a = Read(first, firstPose);
                var b = Read(second, secondPose);
                if (a.Length == 0 || b.Length == 0)
                    throw new System.IO.InvalidDataException("Both occurrences must contain native solids.");
                return Overlap(a, b);
            }
            catch (System.Exception error)
            {
                if (!(error is System.Runtime.InteropServices.COMException) &&
                    error.HResult != unchecked((int)0x80070057)) throw;
                var doc = NewAssembly();
                try
                {
                    var occurrences = doc.ComponentDefinition.Occurrences;
                    var a = app.TransientObjects.CreateObjectCollection();
                    var b = app.TransientObjects.CreateObjectCollection();
                    a.Add(occurrences.Add(first, MatrixFromMm(firstPose)));
                    b.Add(occurrences.Add(second, MatrixFromMm(secondPose)));
                    var results = doc.ComponentDefinition.AnalyzeInterference(a, b);
                    double volume = 0;
                    foreach (InterferenceResult item in results) volume += item.Volume * 1000;
                    return volume;
                }
                finally { doc.Close(true); }
            }
        }

        private AssemblyDocument NewAssembly()
        {
            var kind = DocumentTypeEnum.kAssemblyDocumentObject;
            var template = app.FileManager.GetTemplateFile(kind, SystemOfMeasureEnum.kMetricSystemOfMeasure,
                DraftingStandardEnum.kISO_DraftingStandard);
            return (AssemblyDocument)app.Documents.Add(kind, template, false);
        }

        public void SavePair(string output, string casing, double[] first, string cover, double[] second)
        {
            var doc = NewAssembly();
            var stage = "place casing";
            try
            {
                var occurrences = doc.ComponentDefinition.Occurrences;
                var casingPart = occurrences.Add(casing, MatrixFromMm(first));
                stage = "place cover";
                var coverPart = occurrences.Add(cover, MatrixFromMm(second));
                stage = "update assembly";
                casingPart.Grounded = true;
                coverPart.Grounded = true;
                if (!doc.Update2(false) || occurrences.Count != 2)
                    throw new System.IO.InvalidDataException("Inventor did not update the casing and cover assembly.");
                stage = "save assembly";
                doc.SaveAs(output, false);
            }
            catch (System.Exception error) { throw new System.IO.InvalidDataException(stage + ": " + error.Message, error); }
            finally { doc.Close(true); }
        }
    }
}
