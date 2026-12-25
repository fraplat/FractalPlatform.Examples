using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.UI.DOM;
using System;

namespace FractalPlatform.Sandbox
{
    /// <summary>
    /// Runs an application without user interface: its work ends on DOMForm, nothing is rendered.
    /// Events are raised directly on controls of the active form:
    /// <code>session.Execute(x => x.ActiveForm.FindControl(c => c.Key == "Login").OnClick());</code>
    /// </summary>
    public class HeadlessSession
    {
        private const string LOCAL_IP = "127.0.0.1";

        private readonly UserSession _userSession;

        public HeadlessSession(UserSession userSession)
        {
            _userSession = userSession;
        }

        public DOMForm Start() => Execute(x => x.Application.Start());

        /// <summary>
        /// Can be called from any thread. Errors of the application are thrown to the caller.
        /// </summary>
        /// <returns>Form which is active after the action, null when all forms are closed</returns>
        public DOMForm Execute(Action<UserSession> action)
        {
            lock (_userSession.Application.Instance) //timers work in another thread
            {
                //context belongs to a thread, so it is set before each action
                _userSession.SetUserContext(
                    null,
                    LOCAL_IP,
                    false,
                    null);

                action(_userSession);

                if (!_userSession.HasForms)
                {
                    return null;
                }

                if (!_userSession.ActiveForm.HasValidationErrors) //refresh would lose the errors
                {
                    _userSession.NeedRefreshForm();
                }

                _userSession.RefreshForm();

                return _userSession.ActiveForm;
            }
        }
    }
}
