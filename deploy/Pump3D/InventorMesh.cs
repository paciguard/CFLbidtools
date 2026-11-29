using System.IO;
using Inventor;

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
            try
            {
                var context = app.TransientObjects.CreateTranslationContext();
                context.Type = IOMechanismEnum.kFileBrowseIOMechanism;
                var options = app.TransientObjects.CreateNameValueMap();
                if (!obj.HasSaveCopyAsOptions[document, context, options])
                    throw new InvalidDataException("Cannot set OBJ export options for " + path);
                options.Value["ExportUnits"] = 6; // metres
                options.Value["Resolution"] = 1; // medium display tessellation
                options.Value["ExportFileStructure"] = 0;
                var medium = app.TransientObjects.CreateDataMedium();
                medium.FileName = output;
                obj.SaveCopyAs(document, context, options, medium);
                if (!System.IO.File.Exists(output)) throw new IOException("Missing exported OBJ: " + output);
            }
            finally { document.Close(true); }
        }
    }
}
