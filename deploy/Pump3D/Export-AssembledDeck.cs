using System;
using System.IO;
using Inventor;

public static class ExportAssembledDeck
{
    private static double[] Bounds(Box box)
    {
        return new[] { box.MinPoint.X, box.MinPoint.Y, box.MinPoint.Z, box.MaxPoint.X, box.MaxPoint.Y, box.MaxPoint.Z };
    }

    private static bool SameFrame(double[] first, double[] second)
    {
        for (var i = 0; i < 6; i++)
            if (Math.Abs(first[i] - second[i]) > 0.005) return false;
        return true;
    }

    public static void Export(object application, object occurrence, string output)
    {
        var app = (Application)application;
        var deck = (ComponentOccurrenceProxy)occurrence;
        var standalone = ((PartComponentDefinition)deck.Definition).SurfaceBodies[1];
        var body = app.TransientBRep.Copy(deck.SurfaceBodies[1]);
        var partBox = Bounds(standalone.RangeBox);
        if (!SameFrame(partBox, Bounds(body.RangeBox)))
        {
            var inverse = deck.Transformation.Copy();
            inverse.Invert();
            app.TransientBRep.Transform(body, inverse);
        }
        if (!SameFrame(partBox, Bounds(body.RangeBox)))
            throw new InvalidDataException("The finished deck does not align with the original part coordinate frame.");

        var grout = 0;
        var vents = 0;
        foreach (Face face in body.Faces)
        {
            if (face.SurfaceType != SurfaceTypeEnum.kCylinderSurface) continue;
            var cylinder = (Cylinder)face.Geometry;
            if (Math.Abs(cylinder.Radius - 3.85) < 1e-6) grout++;
            if (Math.Abs(cylinder.Radius - 0.75) < 1e-6) vents++;
        }
        var before = standalone.Volume[0.01];
        var after = body.Volume[0.01];
        if (!body.IsSolid || grout != 12 || vents != 24 || !(after > 0 && after < before))
            throw new InvalidDataException("The assembly deck did not contain the reviewed openings.");

        var part = (PartDocument)app.Documents.Add(DocumentTypeEnum.kPartDocumentObject, "", false);
        try
        {
            var features = part.ComponentDefinition.Features.NonParametricBaseFeatures;
            var def = features.CreateDefinition();
            var entities = app.TransientObjects.CreateObjectCollection();
            entities.Add(body);
            def.BRepEntities = entities;
            def.OutputType = BaseFeatureOutputTypeEnum.kSolidOutputType;
            features.AddByDefinition(def);
            var translator = (TranslatorAddIn)app.ApplicationAddIns.ItemById["{F539FB09-FC01-4260-A429-1818B14D6BAC}"];
            var context = app.TransientObjects.CreateTranslationContext();
            context.Type = IOMechanismEnum.kFileBrowseIOMechanism;
            var settings = app.TransientObjects.CreateNameValueMap();
            if (!translator.HasSaveCopyAsOptions[part, context, settings]) throw new InvalidDataException("OBJ options are unavailable.");
            settings.Value["ExportUnits"] = 6;
            settings.Value["Resolution"] = 1;
            settings.Value["ExportFileStructure"] = 0;
            var target = app.TransientObjects.CreateDataMedium();
            target.FileName = output;
            translator.SaveCopyAs(part, context, settings, target);
            if (!System.IO.File.Exists(output) || new FileInfo(output).Length < 1024) throw new IOException("The constructed mesh is empty.");
            Console.WriteLine("Exported deck with {0} grout bores and {1} vents, in original part coordinates.", grout, vents);
        }
        finally { part.Close(true); }
    }
}
