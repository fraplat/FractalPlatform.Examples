using System;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.TaskTracker
{
    public class TaskTrackerApplication : BaseApplication
    {
        private bool Tasks()
        {
            CloseAllForms();

            return new { NewTask = "New task" }
                .ToCollection("TaskTracker")
                .SetToArrayPath(DocsOf("Tasks").ToStorage("{'Title':$,'Priority':$,'DueDate':$,'Status':$,'IsOverdue':$}"),
                                "Tasks",
                                Constants.FIRST_DOC_ID,
                                true) // adds DocID to the rows
                .SetUIDimension(@"{'Style':'Save:false;Cancel:false',
                                   'NewTask':{'ControlType':'Button'},
                                   'Tasks':[{'Style':'Type:Link;Hide:Number,DocID;Add:false;Del:false','IsOverdue':{'ControlType':'Raw'}}]}")
                .OpenForm();
        }

        public override bool OnOpenForm(FormInfo info)
        {
            if (info.AttrPath.FirstPath != "Tasks")
                return true;

            var taskID = info.Collection.GetWhere(info.AttrPath).UIntValue("{'Tasks':[{'DocID':$}]}");

            DocsWhere("Tasks", taskID).OpenForm(onSave: result => Tasks());

            return false;
        }

        public override bool OnEventDimension(EventInfo info)
        {
            switch (info.Action)
            {
                case "NewTask":
                    return CreateNewDocFor("Tasks", "Tasks")
                          .SetDocument("{'Title':'','Priority':'Medium','DueDate':@Date,'Status':'Todo'}", GetNowDate().ToString("yyyy-MM-dd"))
                          .OpenForm(onSave: result => Tasks());
                case "Remove":
                    DelDoc("Tasks", info.DocID);
                    return Tasks();
                default:
                    return base.OnEventDimension(info);
            }
        }

        private bool IsOverdue(ComputedInfo info) =>
            info.FindFirstValue("Status") != "Done" &&
            DateTime.TryParse(info.FindFirstValue("DueDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dueDate) &&
            dueDate < GetNowDate().Date;

        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "IsOverdue" => IsOverdue(info) ? "<b style='color:#c0392b'>true</b>" : "",
                "NoTagsOrQuotes" => !info.AttrValue.ToString().Any("<\"".Contains), // standard forms print values as is
                _ => base.OnComputedDimension(info)
            };

        public override void OnStart() => Tasks();
    }
}
