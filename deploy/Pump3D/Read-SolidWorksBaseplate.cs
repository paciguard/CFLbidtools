using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SolidWorks.Interop.sldworks;

public static class ReadSolidWorksBaseplate
{
    public sealed class Placement
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Source { get; set; }
        public string Configuration { get; set; }
        public int Triangles { get; set; }
    }

    public static Dictionary<string, object> Export(string source, string folder)
    {
        var app = (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
        if (app.GetDocumentCount() != 0) throw new InvalidOperationException("Use an idle SolidWorks session.");
        int error = 0, warning = 0;
        var doc = app.OpenDoc6(source, 2, 3, "", ref error, ref warning);
        if (doc == null || error != 0) throw new IOException("Cannot open the saved assembly: " + error);
        try
        {
            if (!String.Equals(doc.GetPathName(), source, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected SolidWorks source.");
            var assembly = (IAssemblyDoc)doc;
            assembly.ResolveAllLightWeightComponents(false);
            var configuration = doc.ConfigurationManager.ActiveConfiguration;
            var root = configuration.GetRootComponent3(true);
            var placements = new List<Placement>();
            var skipped = new List<string>();
            WriteChildren(root, folder, placements, skipped);
            var dimensions = new Dictionary<string, double>();
            foreach (var name in new[] { "L@Plane2", "B@Distance6", "i@Distance7", "HF@Distance30",
                    "Hp1@Distance8", "Hm1@Distance14", "Dgrove@Sketch1", "Dgrove2@Sketch7" })
            {
                var dimension = doc.Parameter(name) as IDimension;
                var value = dimension == null ? null : dimension.GetSystemValue3(1, null) as double[];
                if (value != null && value.Length == 1) dimensions.Add(name, value[0] * 1000);
            }
            return new Dictionary<string, object> {
                {"configuration", configuration.Name}, {"openWarning", warning}, {"dimensionsMm", dimensions},
                {"boundsM", assembly.GetBox(0)}, {"placements", placements}, {"unresolved", skipped}
            };
        }
        finally { app.CloseDoc(doc.GetTitle()); }
    }

    private static void WriteChildren(IComponent2 parent, string folder, List<Placement> list, List<string> unresolved)
    {
        foreach (IComponent2 component in parent.GetChildren() as object[] ?? new object[0])
        {
            if (component.IsSuppressed() || component.IsHidden(true)) continue;
            var model = component.GetModelDoc2() as IModelDoc2;
            if (model == null) { unresolved.Add(component.Name2); continue; }
            if (model is IAssemblyDoc) { WriteChildren(component, folder, list, unresolved); continue; }
            if (!(model is IPartDoc)) { unresolved.Add(component.Name2); continue; }
            var transform = (double[])component.Transform2.ArrayData;
            if (transform.Length != 16 || Math.Abs(transform[12] - 1) > 1e-8)
                throw new InvalidDataException("Non-rigid SolidWorks transform: " + component.Name2);
            object bodiesInfo;
            var bodies = component.GetBodies3(0, out bodiesInfo) as object[];
            if (bodies == null || bodies.Length == 0) { unresolved.Add(component.Name2); continue; }

            var id = "sw-" + (list.Count + 1).ToString("D3", CultureInfo.InvariantCulture);
            var target = Path.Combine(folder, id + ".obj");
            int count = 0;
            using (var writer = new StreamWriter(target, false, new UTF8Encoding(false)))
            {
                foreach (IBody2 body in bodies)
                    foreach (IFace2 face in body.GetFaces() as object[] ?? new object[0])
                    {
                        var points = face.GetTessTriangles(true) as float[];
                        var normals = face.GetTessNorms() as float[];
                        if (points == null || normals == null || points.Length != normals.Length || points.Length % 9 != 0)
                            throw new InvalidDataException("Incomplete SolidWorks tessellation: " + component.Name2);
                        for (var i = 0; i < points.Length; i += 9)
                        {
                            for (var j = i; j < i + 9; j += 3)
                            {
                                WriteVector(writer, "v", points, j, transform, true);
                                WriteVector(writer, "vn", normals, j, transform, false);
                            }
                            int k = count * 3 + 1;
                            writer.WriteLine("f {0}//{0} {1}//{1} {2}//{2}", k, k+1, k+2);
                            count++;
                        }
                    }
            }
            if (count == 0) { unresolved.Add(component.Name2); continue; }
            list.Add(new Placement { Id = id, Name = component.Name2, Source = component.GetPathName(),
                Configuration = component.ReferencedConfiguration, Triangles = count });
        }
    }

    private static void WriteVector(StreamWriter writer, string kind, float[] values, int i, double[] t, bool position)
    {
        var x = values[i]; var y = values[i + 1]; var z = values[i + 2];
        writer.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0} {1:G17} {2:G17} {3:G17}", kind,
            x*t[0] + y*t[3] + z*t[6] + (position ? t[9] : 0),
            x*t[1] + y*t[4] + z*t[7] + (position ? t[10] : 0),
            x*t[2] + y*t[5] + z*t[8] + (position ? t[11] : 0)));
    }
}
