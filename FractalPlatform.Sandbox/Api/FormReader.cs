using FractalPlatform.Client.UI.DOM;
using FractalPlatform.Client.UI.DOM.Controls;
using FractalPlatform.Client.UI.DOM.Controls.Component;
using FractalPlatform.Client.UI.DOM.Controls.Grid;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Dimensions.Filter;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Storages;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Describes DOMForm, its document and dimensions as JSON.
    /// </summary>
    public static class FormReader
    {
        public static JObject ReadForm(
            DOMForm form,
            bool isHiddenIncluded)
        {
            var result = new JObject
            {
                ["name"] = form.Name,
                ["title"] = form.Text,
                ["docID"] = form.IsAllDocs ? null : form.DocID,
                ["isList"] = form.IsAllDocs
            };

            AddNotEmpty(result, "parentPath", form.ParentKey.IsEmpty ? null : form.ParentKey.ToString());
            AddNotEmpty(result, "layout", form.HasLayout ? form.Layout : null);
            AddNotEmpty(result, "filter", form.Filter);

            var page = form.GetCurrentPage();

            if (page != null)
            {
                result["page"] = page;
                result["totalPages"] = GetTotalPages(form);
            }

            result["events"] = ReadFormEvents(form);

            var controls = new JArray();

            AddControls(
                form.Controls,
                null,
                true,
                isHiddenIncluded,
                controls);

            result["controls"] = controls;

            return result;
        }

        public static uint? GetTotalPages(DOMForm form)
        {
            if (form.Context.FormFactory.ActiveCollection != form.Collection)
            {
                return null; //the platform counts pages of the active form only
            }

            try
            {
                return form.GetTotalPages();
            }
            catch (DivideByZeroException)
            {
                return null; //size of a page is not set in Pagination dimension
            }
        }

        public static JArray ReadValidationErrors(DOMForm form)
        {
            var errors = GetControls(form).Where(x => x.HasValidationError)
                                          .Select(x => new JObject
                                          {
                                              ["control"] = x.Name,
                                              ["dimension"] = x.ValidationError.DimensionType.ToString(),
                                              ["message"] = x.ValidationError.ToString()
                                          });

            return new JArray(errors);
        }

        public static List<DOMControl> GetControls(DOMForm form)
        {
            var result = new List<DOMControl>();

            void Add(List<DOMControl> controls)
            {
                foreach (var control in controls)
                {
                    result.Add(control);

                    Add(control.Controls);
                }
            }

            Add(form.Controls);

            return result;
        }

        private static JArray ReadFormEvents(DOMForm form)
        {
            var events = new JArray();

            void Add(
                bool isVisible,
                string name,
                string text)
            {
                if (isVisible)
                {
                    events.Add(new JObject
                    {
                        ["event"] = name,
                        ["text"] = text
                    });
                }
            }

            Add(form.IsSaveButtonVisible, "save", form.SaveButtonText);
            Add(form.IsUpdateButtonVisible, "update", form.UpdateButtonText);
            Add(form.IsRefreshButtonVisible, "refresh", form.RefreshButtonText);
            Add(form.IsCancelButtonVisible, "cancel", form.CancelButtonText);
            Add(form.IsPrevPageButtonVisible && form.IsPrevPageButtonEnabled, "prevPage", form.PrevPageButtonText);
            Add(form.IsNextPageButtonVisible && form.IsNextPageButtonEnabled, "nextPage", form.NextPageButtonText);
            Add(form.IsFilterButtonVisible, "filter", form.FilterButtonText);

            return events;
        }

        private static void AddControls(
            List<DOMControl> controls,
            string group,
            bool isParentVisible,
            bool isHiddenIncluded,
            JArray result)
        {
            foreach (var control in controls)
            {
                var isVisible = isParentVisible && control.Visible;

                if (!isVisible && !isHiddenIncluded)
                {
                    continue;
                }

                var isGroup = control is GroupBoxDOMControl;

                if (!isGroup || control.HasContextMenu)
                {
                    result.Add(ReadControl(
                        control,
                        group,
                        isVisible));
                }

                AddControls(
                    control.Controls,
                    isGroup && !((GroupBoxDOMControl)control).IsRoot ? control.Key : group,
                    isVisible,
                    isHiddenIncluded,
                    result);
            }
        }

        private static JObject ReadControl(
            DOMControl control,
            string group,
            bool isVisible)
        {
            var result = new JObject
            {
                ["name"] = control.Name,
                ["key"] = control.Key,
                ["type"] = control.ControlType
            };

            AddNotEmpty(result, "group", group);

            if (!isVisible)
            {
                result["visible"] = false;
            }

            if (!control.Enabled)
            {
                result["enabled"] = false;
            }

            if (control.ReadOnly)
            {
                result["readOnly"] = true;
            }

            AddNotEmpty(result, "toolTip", control.ToolTip);

            var events = new JArray();

            if (control is GridDOMControl grid)
            {
                AddGrid(
                    grid,
                    result,
                    events);
            }
            else
            {
                if (control is ComponentDOMControl component)
                {
                    result["value"] = ParseJson(component.Value);

                    result["parts"] = new JArray(GetParts(component.Root).Select(x => new JObject
                    {
                        ["name"] = x.Name,
                        ["key"] = x.Key,
                        ["value"] = x.Value
                    }));

                    events.Add("click");
                }
                else if (control is not GroupBoxDOMControl)
                {
                    result["value"] = control.Value;
                }

                if (control is ComboBoxDOMControl comboBox)
                {
                    result["items"] = new JArray(comboBox.Items);
                }
                else if (control is TextBoxDOMControl textBox)
                {
                    if (textBox.EnumItems != null)
                    {
                        result["items"] = new JArray(textBox.EnumItems);
                    }

                    if (textBox.IsCaptcha)
                    {
                        result["captcha"] = textBox.CaptchaValue;
                    }

                    if (textBox.HasSubForm)
                    {
                        events.Add("open");
                    }
                }

                if (control is ButtonDOMControl or LinkDOMControl or LabelDOMControl or PictureDOMControl ||
                    (control.ParentForm.HasLayout && control is not (GroupBoxDOMControl or ComponentDOMControl))) //html can make a link from any control
                {
                    events.Add("click");
                }

                if (control.IsEditable && !control.ReadOnly)
                {
                    events.Add("change");
                }

                if (control.HasContextMenu)
                {
                    events.Add("menu");

                    result["menu"] = ReadMenu(control.ContextMenu);
                }
            }

            if (control.Enabled && isVisible && events.Count > 0)
            {
                result["events"] = events;
            }

            if (control.HasValidationError)
            {
                result["error"] = control.ValidationError.ToString();
            }

            return result;
        }

        private static void AddGrid(
            GridDOMControl grid,
            JObject result,
            JArray events)
        {
            var columns = grid.DataTable
                              .Columns
                              .Cast<DataColumn>()
                              .Select(x => x.ColumnName)
                              .Where(x => x != Constants.NumberColumn)
                              .ToList();

            result["columns"] = new JArray(columns);

            var rows = new JArray();

            for (int i = 0; i < grid.DataTable.Rows.Count; i++)
            {
                var dataRow = grid.DataTable.Rows[i];

                var row = new JObject { ["index"] = i };

                if (grid.ParentForm.IsAllDocs)
                {
                    row["docID"] = grid.GetParentKeyByIndex((uint)i).GetDocID2();
                }

                var values = new JObject();

                foreach (var column in columns.Where(x => !dataRow.IsNull(x)))
                {
                    values[column] = dataRow[column].ToString();
                }

                row["values"] = values;

                if (i < grid.ContextMenus.Count && grid.ContextMenus[i].Count > 0)
                {
                    row["menu"] = ReadMenu(grid.ContextMenus[i]);
                }

                rows.Add(row);
            }

            result["rows"] = rows;

            if (rows.Count > 0)
            {
                events.Add("open");
                events.Add("click");
            }

            if (grid.IsAllowCreate)
            {
                events.Add("addRow");
            }

            if (grid.IsAllowDelete)
            {
                events.Add("deleteRow");
            }

            if (grid.HasSorting)
            {
                events.Add("sort");
            }

            if (grid.HasContextMenu)
            {
                events.Add("menu");
            }
        }

        //FindControl of the platform looks only at the first part
        public static IEnumerable<ControlInfo> GetParts(IControlInfo info)
        {
            return info switch
            {
                null => Array.Empty<ControlInfo>(),
                ControlInfo part => new[] { part },
                _ => info.SelectMany(GetParts)
            };
        }

        private static JArray ReadMenu(ContextMenu menu)
        {
            return new JArray(menu.Select(x => new JObject
            {
                ["action"] = x.Action,
                ["text"] = x.Text
            }));
        }

        public static JObject ReadFormState(
            DOMForm form,
            bool isDocumentsIncluded)
        {
            var result = new JObject
            {
                ["name"] = form.Name,
                ["docID"] = form.IsAllDocs ? null : form.DocID,
                ["isList"] = form.IsAllDocs
            };

            AddNotEmpty(result, "filter", form.Filter);

            if (isDocumentsIncluded)
            {
                result.Merge(ReadDocuments(form));

                result.Remove("form"); //the same as name
            }
            else
            {
                result["collection"] = form.Collection.Name;

                AddNotEmpty(result, "parentPath", form.ParentKey.IsEmpty ? null : form.ParentKey.ToString());
            }

            return result;
        }

        public static JObject ReadDocuments(DOMForm form)
        {
            var context = form.Context;

            JArray read()
            {
                var docIDs = form.IsAllDocs ?
                                form.Collection.GetAll(context).GetDocIDs() :
                                new[] { form.DocID };

                return new JArray(docIDs.Select(docID => new JObject
                {
                    ["docID"] = docID,
                    ["document"] = ParseJson(form.Collection.DocumentStorage.ToJson(
                        context,
                        docID))
                }));
            }

            var result = new JObject
            {
                ["form"] = form.Name,
                ["collection"] = form.Collection.Name
            };

            AddNotEmpty(result, "parentPath", form.ParentKey.IsEmpty ? null : form.ParentKey.ToString());

            result["documents"] = ReadWithoutFilter(
                form,
                read);

            return result;
        }

        //filter of a list cuts attributes which do not match, so documents would look broken
        private static JArray ReadWithoutFilter(
            DOMForm form,
            Func<JArray> read)
        {
            var dimension = form.Collection.GetDimension(DimensionType.Filter);

            if (dimension?.GetState() is not FilterState state || string.IsNullOrEmpty(state.Filter))
            {
                return read();
            }

            var context = form.Context;

            var dimensionStates = context.DimensionStates;

            var emptyState = state.Clone();

            emptyState.Filter = null;

            try
            {
                dimension.SetState(emptyState);

                context.DimensionStates = new DimensionStates();

                return read();
            }
            finally
            {
                dimension.SetState(state);

                context.DimensionStates = dimensionStates;
            }
        }

        public static JObject ReadDimensions(
            DOMForm form,
            string type)
        {
            var dimensions = form.Collection
                                 .GetDimensions()
                                 .Where(x => type == null || x.DimensionType.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                                 .ToList();

            if (type != null && dimensions.Count == 0)
            {
                var names = form.Collection.GetDimensions().Select(x => x.DimensionType);

                throw new ApiException($"Collection '{form.Name}' does not have dimension '{type}'. It has: {string.Join(", ", names)}.");
            }

            var settings = new JObject();

            foreach (var dimension in dimensions)
            {
                settings[dimension.DimensionType.ToString()] = ReadSettings(
                    form.Context,
                    dimension.Storage);
            }

            return new JObject
            {
                ["form"] = form.Name,
                ["collection"] = form.Collection.Name,
                ["dimensions"] = settings
            };
        }

        //some dimensions, like Patch, are added by the platform and have no settings
        private static JToken ReadSettings(
            Context context,
            Storage storage)
        {
            return storage == null || storage.IsEmpty ?
                    JValue.CreateNull() :
                    ParseJson(storage.ToJson(
                        context,
                        Constants.BASE_DOC_ID));
        }

        public static JToken ParseJson(string json)
        {
            if (json == null)
            {
                return JValue.CreateNull();
            }

            try
            {
                using var reader = new JsonTextReader(new System.IO.StringReader(json))
                {
                    DateParseHandling = DateParseHandling.None //dates are shown as they are stored
                };

                return JToken.ReadFrom(reader);
            }
            catch (JsonException)
            {
                return json;
            }
        }

        private static void AddNotEmpty(
            JObject result,
            string name,
            string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                result[name] = value;
            }
        }
    }
}
