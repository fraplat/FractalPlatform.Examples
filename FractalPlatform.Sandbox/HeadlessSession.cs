using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.UI.DOM;
using FractalPlatform.Client.UI.DOM.Controls;
using FractalPlatform.Database.Engine;
using FractalPlatform.Sandbox.Web;
using System;

namespace FractalPlatform.Sandbox
{
    /// <summary>
    /// Runs an application without user interface: its work ends on DOMForm, nothing is rendered.
    /// Events are raised by the same code which handles requests of a browser.
    /// </summary>
    public class HeadlessSession
    {
        private const string LOCAL_IP = "127.0.0.1";

        private const string CAPTCHA = "1000"; //the same value as in AutoTesting of the platform

        public UserSession UserSession { get; }

        public WebSessionManager Manager { get; }

        public HeadlessSession(UserSession userSession)
        {
            UserSession = userSession;

            Manager = new WebSessionManager(userSession);
        }

        /// <summary>
        /// Raises an event and refreshes the active form. Errors of the application are thrown to the caller.
        /// </summary>
        /// <param name="action">Returns true when a browser would be redirected: a list has to read data for a new page or filter</param>
        /// <param name="onCompleted">Called for the refreshed form with the result of the action</param>
        public void Execute(
            Func<UserSession, bool> action,
            Action<bool> onCompleted = null)
        {
            lock (UserSession.Application.Instance) //timers work in another thread
            {
                SetUserContext();

                var needRedirect = action(UserSession);

                if (!UserSession.HasForms)
                {
                    onCompleted?.Invoke(needRedirect);

                    return;
                }

                if (!UserSession.ActiveForm.HasValidationErrors) //refresh would lose the errors
                {
                    if (needRedirect && UserSession.Context.HasDimensionStates)
                    {
                        UserSession.SaveData();

                        UserSession.ReloadData();
                    }

                    UserSession.NeedRefreshForm();
                }

                UserSession.RefreshForm();

                onCompleted?.Invoke(needRedirect);
            }
        }

        /// <summary>
        /// Reads a form without any change of the session.
        /// </summary>
        public T Read<T>(
            DOMForm form,
            Func<T> func)
        {
            lock (UserSession.Application.Instance)
            {
                SetUserContext();

                var context = UserSession.Context;

                var collIdentity = context.CollIdentity.Clone();

                var rootStorage = context.RootDocumentStorage;

                var rootDocID = context.RootDocumentID;

                try
                {
                    if (form != null)
                    {
                        var collectionID = form.Collection.CollectionID;

                        context.CollIdentity.CollectionID = collectionID != Constants.LOCAL_COLLECTION_ID ? collectionID : 0;

                        SetCaptcha(form);
                    }

                    return func();
                }
                finally
                {
                    context.SetCollIdentity(collIdentity);

                    context.RootDocumentStorage = rootStorage;

                    context.RootDocumentID = rootDocID;
                }
            }
        }

        //context belongs to a thread, so it is set before each action
        private void SetUserContext() => UserSession.SetUserContext(
            null,
            LOCAL_IP,
            false,
            null);

        //value of captcha is made by rendering, which does not work here
        private static void SetCaptcha(DOMForm form)
        {
            foreach (var control in form.FindControls(x => x is TextBoxDOMControl { IsCaptcha: true }))
            {
                ((TextBoxDOMControl)control).CaptchaValue = CAPTCHA;
            }
        }
    }
}
