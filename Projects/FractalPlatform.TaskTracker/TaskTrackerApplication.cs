using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.TaskTracker
{
    public class TaskTrackerApplication : BaseApplication
    {
        private class TaskItem
        {
            public string Title { get; set; }
            public string Priority { get; set; }
            public string DueDate { get; set; }
            public string Status { get; set; }
        }

        private bool IsOverdue(string dueDate, string status) =>
            status != "Done" &&
            DateTime.TryParse(dueDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
            date < GetNowDate();

        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "IsOverdue" => IsOverdue(info.FindFirstValue("DueDate"), info.FindFirstValue("Status")),
                _ => base.OnComputedDimension(info)
            };

        private object GetRow(uint docID)
        {
            var task = DocsWhere("Tasks", docID).SelectOne<TaskItem>();
            var isDone = task.Status == "Done";
            var isOverdue = IsOverdue(task.DueDate, task.Status);

            return new
            {
                ID = docID,
                Title = Html(task.Title),
                task.Priority,
                DueDate = FormatDate(task.DueDate),
                State = isOverdue ? "Overdue" : task.Status,
                RowClass = isOverdue ? "row-overdue" : isDone ? "row-done" : "row-todo",
                MarkDone = isDone ? "Reopen" : "Mark done",
                EditTask = "Edit",
                DeleteTask = "Delete"
            };
        }

        // Layout aliases print values as is, so user text is escaped here
        private static string Html(string value) =>
            (value ?? "").Replace("&", "&amp;")
                         .Replace("<", "&lt;")
                         .Replace(">", "&gt;")
                         .Replace("\"", "&quot;")
                         .Replace("'", "&#39;");

        private static string FormatDate(string value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ?
                date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "-";

        // The list is built in code, so the database keeps the single Tasks collection
        private bool OpenTasks()
        {
            CloseAllForms();

            return new
            {
                AddTask = "Add task"
            }
            .ToCollection("TaskList")
            .MergeToArrayPath(DocsOf("Tasks").GetDocIDs().Select(GetRow), "Tasks")
            .SetUIDimension("{'Layout':'Tasks','IsRawPage':true}")
            .OpenForm();
        }

        private uint GetTaskID(EventInfo info) =>
            uint.Parse(info.Collection
                           .GetWhere(info.AttrPath)
                           .Value("{'Tasks':[{'ID':$}]}"));

        private bool ToggleDone(EventInfo info)
        {
            var task = DocsWhere("Tasks", GetTaskID(info));

            task.Update("{'Status':@Status}", task.Value("{'Status':$}") == "Done" ? "Todo" : "Done");

            return OpenTasks();
        }

        private bool DeleteTask(EventInfo info)
        {
            var taskID = GetTaskID(info);

            return MessageBoxYesNo("Delete this task?",
                                   "Delete task",
                                   onSave: result =>
                                   {
                                       DelDoc("Tasks", taskID);

                                       OpenTasks();
                                   });
        }

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "AddTask"    => CreateNewTask(),
                "EditTask"   => DocsWhere("Tasks", GetTaskID(info)).OpenForm(onSave: result => OpenTasks()),
                "MarkDone"   => ToggleDone(info),
                "DeleteTask" => DeleteTask(info),
                _ => base.OnEventDimension(info)
            };

        // Opens an empty form with the same rules as the Tasks collection
        private bool CreateNewTask()
        {
            var tasks = DocsOf("Tasks").ToCollection();

            var newTask = new
            {
                Title = "",
                Priority = "Medium",
                DueDate = "",
                Status = "Todo",
                IsOverdue = false
            }
            .ToCollection("NewTask");

            foreach (var type in new[] { DimensionType.UI, DimensionType.Enum, DimensionType.Validation })
            {
                newTask.SetDimension(type, tasks.ToJson(type, Constants.BASE_DOC_ID));
            }

            return newTask.OpenForm(onSave: result =>
            {
                AddDoc("Tasks", result.Collection.ToJson());

                OpenTasks();
            });
        }

        public override void OnStart() => OpenTasks();
    }
}
