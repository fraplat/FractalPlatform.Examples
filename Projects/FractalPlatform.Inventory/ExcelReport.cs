using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FractalPlatform.Inventory
{
    // Builds a one sheet .xlsx workbook. The parts are stored in the zip package without compression
    public static class ExcelReport
    {
        private const string XmlHeader = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

        private const string MainNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        private const string RelationNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        private const string PackageNamespace = "http://schemas.openxmlformats.org/package/2006";

        // Cells of decimal or int type are written as numbers, other cells as text
        public static byte[] Create(string sheetName, IEnumerable<object[]> rows)
        {
            var type = "application/vnd.openxmlformats-officedocument.spreadsheetml";

            return Zip(new[]
            {
                ("[Content_Types].xml",
                 $"{XmlHeader}<Types xmlns=\"{PackageNamespace}/content-types\">" +
                 "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                 "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                 $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{type}.sheet.main+xml\"/>" +
                 $"<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"{type}.worksheet+xml\"/></Types>"),
                ("_rels/.rels",
                 $"{XmlHeader}<Relationships xmlns=\"{PackageNamespace}/relationships\">" +
                 $"<Relationship Id=\"rId1\" Type=\"{RelationNamespace}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"),
                ("xl/workbook.xml",
                 $"{XmlHeader}<workbook xmlns=\"{MainNamespace}\" xmlns:r=\"{RelationNamespace}\">" +
                 $"<sheets><sheet name=\"{Escape(sheetName)}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>"),
                ("xl/_rels/workbook.xml.rels",
                 $"{XmlHeader}<Relationships xmlns=\"{PackageNamespace}/relationships\">" +
                 $"<Relationship Id=\"rId1\" Type=\"{RelationNamespace}/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>"),
                ("xl/worksheets/sheet1.xml",
                 $"{XmlHeader}<worksheet xmlns=\"{MainNamespace}\"><sheetData>" +
                 string.Concat(rows.Select(x => $"<row>{string.Concat(x.Select(GetCell))}</row>")) +
                 "</sheetData></worksheet>")
            });
        }

        private static string GetCell(object value) =>
            value is decimal || value is int ?
                $"<c><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>" :
                $"<c t=\"inlineStr\"><is><t>{Escape(value?.ToString())}</t></is></c>";

        private static string Escape(string value) =>
            new string((value ?? "").Where(x => x >= ' ').ToArray())
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;");

        private static byte[] Zip((string Name, string Text)[] parts)
        {
            var body = new List<byte>();
            var directory = new List<byte>();

            void Add(List<byte> target, int size, params uint[] values)
            {
                foreach (var value in values)
                {
                    for (int i = 0; i < size; i++)
                    {
                        target.Add((byte)(value >> 8 * i));
                    }
                }
            }

            foreach (var part in parts)
            {
                var name = Encoding.UTF8.GetBytes(part.Name);
                var data = Encoding.UTF8.GetBytes(part.Text);
                var offset = (uint)body.Count;
                var header = new List<byte>();

                // version, flags, method (stored), time, date (1 January 1980)
                Add(header, 2, 20, 0, 0, 0, 33);
                Add(header, 4, GetCrc32(data), (uint)data.Length, (uint)data.Length);
                Add(header, 2, (uint)name.Length, 0);

                Add(body, 4, 0x04034b50);
                body.AddRange(header);
                body.AddRange(name);
                body.AddRange(data);

                Add(directory, 4, 0x02014b50);
                Add(directory, 2, 20);
                directory.AddRange(header);
                Add(directory, 2, 0, 0, 0);
                Add(directory, 4, 0, offset);
                directory.AddRange(name);
            }

            var directoryOffset = (uint)body.Count;

            body.AddRange(directory);

            Add(body, 4, 0x06054b50);
            Add(body, 2, 0, 0, (uint)parts.Length, (uint)parts.Length);
            Add(body, 4, (uint)directory.Count, directoryOffset);
            Add(body, 2, 0);

            return body.ToArray();
        }

        private static uint GetCrc32(byte[] data)
        {
            var crc = 0xFFFFFFFF;

            foreach (var item in data)
            {
                crc ^= item;

                for (int i = 0; i < 8; i++)
                {
                    crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
                }
            }

            return ~crc;
        }
    }
}
