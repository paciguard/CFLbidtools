using System.Collections.Generic;
using System.IO;
using Inventor;
using Path = System.IO.Path;

namespace CflPump3D
{
    public sealed class InventorMesh
    {
        private readonly Application app;
        private readonly TranslatorAddIn obj;

        public InventorMesh(object application)
        {
            app = (Application)application;
            obj = (TranslatorAddIn)app.ApplicationAddIns.ItemById["{F539FB09-FC01-4260-A429-1818B14D6BAC}"];
            obj.Activate();
        }

        public void Export(string path, string output)
        {
            var open = app.TransientObjects.CreateNameValueMap();
            open.Add("SkipAllUnresolvedFiles", true);
            var document = (PartDocument)app.Documents.OpenWithOptions(path, open, false);
            try { ExportPart(document, output); }
            finally { document.Close(true); }
        }

        private static bool SameMemberFile(string actual, string expected)
        {
            if (actual == expected) return true;
            if (string.IsNullOrEmpty(actual)) return false;
            var key = expected.IndexOf('[');
            var current = actual.IndexOf('[');
            return key >= 0 && current >= 0 && actual.Substring(current) == expected.Substring(key);
        }

        public string ExportMember(string path, string memberName, string memberFile, string output,
            bool activateRowFirst = false)
        {
            var document = (PartDocument)app.Documents.Open(path, false);
            PartDocument generated = null;
            var stage = "verify factory and member";
            try
            {
                var definition = document.ComponentDefinition;
                if (!definition.IsiPartFactory) throw new InvalidDataException("Source is not an iPart factory.");
                var factory = definition.iPartFactory;
                if (factory.CustomFactory) throw new InvalidDataException("Custom iPart inputs are not specified.");
                var directory = Path.GetDirectoryName(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
                var cache = Path.GetFullPath(factory.MemberCacheDir);
                if (!(cache + Path.DirectorySeparatorChar).StartsWith(directory, System.StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Member cache is outside the isolated factory folder: " + cache);

                iPartTableRow match = null;
                string actualName = null;
                foreach (iPartTableRow row in factory.TableRows)
                {
                    if (row.MemberName != memberName) continue;
                    actualName = row.PartName;
                    if (!SameMemberFile(actualName, memberFile)) continue;
                    if (match != null) throw new InvalidDataException("Ambiguous iPart row: " + memberName);
                    match = row;
                }
                if (match == null || Path.GetFileName(memberFile) != memberFile)
                    throw new InvalidDataException("The reviewed member name and file no longer match the table. Current file: " + actualName);

                if (activateRowFirst)
                {
                    stage = "activate exact factory row";
                    factory.DefaultRow = match;
                    if (factory.DefaultRow.MemberName != memberName || !document.Update2(false))
                        throw new InvalidDataException("The factory could not calculate the reviewed row.");
                }

                stage = "create iPart member";
                iPartMember member;
                try { member = factory.CreateMember(match); }
                catch (System.Runtime.InteropServices.COMException error)
                {
                    if (!activateRowFirst || error.HResult != unchecked((int)0x80004005)) throw;
                    stage = "save standalone solid from the exact factory row";
                    if (factory.DefaultRow.MemberName != memberName || !document.Update2(false))
                        throw new InvalidDataException("The factory row could not be revalidated.");
                    return ExportCalculatedSolid(document, directory, memberFile, output);
                }
                stage = "verify generated member identity";
                generated = (PartDocument)member.Parent.Document;
                var generatedPath = Path.GetFullPath(generated.FullFileName);
                if (!generatedPath.StartsWith(directory, System.StringComparison.OrdinalIgnoreCase) ||
                    member.Row.MemberName != memberName || !SameMemberFile(Path.GetFileName(generatedPath), memberFile))
                    throw new InvalidDataException("Inventor returned a different member or output location.");
                stage = "update generated geometry";
                if (!generated.Update2(false)) throw new InvalidDataException("The member failed Inventor regeneration.");
                var hasSolid = false;
                foreach (SurfaceBody body in generated.ComponentDefinition.SurfaceBodies)
                    if (body.IsSolid && body.Volume[0.01] > 0) hasSolid = true;
                if (!hasSolid) throw new InvalidDataException("The regenerated member has no solid.");
                stage = "tessellate positive-volume solid";
                ExportPart(generated, output);
                return generatedPath;
            }
            catch (System.Exception error)
            {
                throw new InvalidDataException(stage + ": " + error.Message, error);
            }
            finally
            {
                if (generated != null) generated.Close(true);
                document.Close(true);
            }
        }

        private string ExportCalculatedSolid(PartDocument factory, string directory, string memberFile, string output)
        {
            var original = new List<SurfaceBody>();
            foreach (SurfaceBody body in factory.ComponentDefinition.SurfaceBodies)
                if (body.IsSolid && body.Volume[0.01] > 0) original.Add(body);
            if (original.Count == 0) throw new InvalidDataException("No calculated native solid.");

            var kind = DocumentTypeEnum.kPartDocumentObject;
            var template = app.FileManager.GetTemplateFile(kind, SystemOfMeasureEnum.kMetricSystemOfMeasure,
                DraftingStandardEnum.kISO_DraftingStandard);
            var part = (PartDocument)app.Documents.Add(kind, template, false);
            try
            {
                var definition = part.ComponentDefinition;
                foreach (var body in original)
                    definition.Features.NonParametricBaseFeatures.Add(app.TransientBRep.Copy(body),
                        app.TransientGeometry.CreateMatrix());

                if (!part.Update2(false) || definition.SurfaceBodies.Count != original.Count)
                    throw new InvalidDataException("Standalone solid count or update differs from the factory.");
                for (var i = 0; i < original.Count; i++)
                {
                    var before = original[i];
                    var after = definition.SurfaceBodies[i + 1];
                    var a = before.RangeBox;
                    var b = after.RangeBox;
                    if (!after.IsSolid || before.Faces.Count != after.Faces.Count ||
                        System.Math.Abs(before.Volume[0.01] - after.Volume[0.01]) > before.Volume[0.01] * 1e-7 ||
                        a.MinPoint.DistanceTo(b.MinPoint) > 1e-6 || a.MaxPoint.DistanceTo(b.MaxPoint) > 1e-6)
                        throw new InvalidDataException("Standalone shape differs from the calculated factory solid.");
                }
                const string summary = "{F29F85E0-4FF9-1068-AB91-08002B27B3D9}";
                part.PropertySets[summary].ItemByPropId[5].Value = factory.PropertySets[summary].ItemByPropId[5].Value;
                var target = Directory.CreateDirectory(Path.Combine(directory, "verified-solid")).FullName;
                var nativePath = Path.Combine(target, memberFile);
                part.SaveAs(nativePath, false);
                ExportPart(part, output);
                return nativePath;
            }
            finally { part.Close(true); }
        }

        public StepNode[] ExportStep(string path, string output)
        {
            var translator = (TranslatorAddIn)app.ApplicationAddIns.ItemById["{90AF7F40-0C01-11D5-8E83-0010B541CD80}"];
            translator.Activate();
            var context = app.TransientObjects.CreateTranslationContext();
            context.Type = IOMechanismEnum.kFileBrowseIOMechanism;
            var options = app.TransientObjects.CreateNameValueMap();
            options.Value["ImportAASP"] = false;
            options.Value["ImportSolid"] = true;
            options.Value["ImportSurface"] = false;
            options.Value["ImportWire"] = false;
            options.Value["SaveComponentDuringLoad"] = false;
            options.Value["SaveToDisk"] = false;
            options.Value["AssociativeImport"] = false;
            var medium = app.TransientObjects.CreateDataMedium();
            medium.FileName = path;
            object imported;
            translator.Open(medium, context, options, out imported);
            var document = imported as AssemblyDocument;
            if (document == null) throw new InvalidDataException("The STEP did not import as an assembly.");
            try { return Traverse(document.ComponentDefinition, output, "", new Dictionary<string, string>()); }
            finally { document.Close(true); }
        }

        private StepNode[] Traverse(AssemblyComponentDefinition definition, string output, string parent,
            Dictionary<string, string> meshes)
        {
            var result = new List<StepNode>();
            for (int i = 1; i <= definition.Occurrences.Count; i++)
            {
                var occurrence = definition.Occurrences[i];
                if (occurrence.Suppressed) continue;
                var id = parent + i;
                var node = new StepNode { Id = id, Name = occurrence.Name, Transform = new double[16] };
                var matrix = occurrence.Transformation;
                for (int row = 1; row <= 4; row++)
                    for (int col = 1; col <= 4; col++)
                        node.Transform[(row - 1) * 4 + col - 1] = matrix.Cell[row, col] / (row < 4 && col == 4 ? 100 : 1);
                var subassembly = occurrence.Definition as AssemblyComponentDefinition;
                if (subassembly != null)
                    node.Children = Traverse(subassembly, output, id + ".", meshes);
                else
                {
                    var part = occurrence.Definition as PartComponentDefinition;
                    if (part == null || part.SurfaceBodies.Count == 0)
                        throw new InvalidDataException("No imported body for " + node.Name);
                    var document = (PartDocument)part.Document;
                    string name;
                    if (!meshes.TryGetValue(document.InternalName, out name))
                    {
                        name = "step-" + id.Replace('.', '-');
                        ExportPart(document, System.IO.Path.Combine(output, name + ".obj"));
                        meshes.Add(document.InternalName, name);
                    }
                    node.Mesh = name;
                }
                result.Add(node);
            }
            return result.ToArray();
        }

        private void ExportPart(PartDocument document, string output)
        {
            var context = app.TransientObjects.CreateTranslationContext();
            context.Type = IOMechanismEnum.kFileBrowseIOMechanism;
            var options = app.TransientObjects.CreateNameValueMap();
            if (!obj.HasSaveCopyAsOptions[document, context, options])
                throw new InvalidDataException("Cannot set OBJ export options for " + document.DisplayName);
            options.Value["ExportUnits"] = 6; // metres
            options.Value["Resolution"] = 1; // medium display tessellation
            options.Value["ExportFileStructure"] = 0;
            var medium = app.TransientObjects.CreateDataMedium();
            medium.FileName = output;
            obj.SaveCopyAs(document, context, options, medium);
            if (!System.IO.File.Exists(output)) throw new IOException("Missing exported OBJ: " + output);
        }
    }

    public sealed class StepNode
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Mesh { get; set; }
        public double[] Transform { get; set; }
        public StepNode[] Children { get; set; }
    }
}
