using System;
using System.Threading.Tasks;
using UIKit;
using Foundation;
using Praeclarum.IO;
using System.IO;
using System.Globalization;
using System.Linq;
using Praeclarum.App;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using WebKit;
using CoreGraphics;

namespace Praeclarum.UI
{
	[Register ("DocumentAppDelegate")]
	public class DocumentAppDelegate : UIApplicationDelegate
	{
		protected static readonly bool ios13 = UIDevice.CurrentDevice.CheckSystemVersion (13, 0);

		public ReviewNagging ReviewNagging { get; private set; }

		protected UIWindow window;

		protected readonly MRU mru = new MRU ();

		protected bool useDocumentBrowser;

		public override UIWindow Window {
			get {
				return window;
			}
			set {
			}
		}

		public DocumentApplication App { get; protected set; }
		public static string AppName => Shared?.App?.Name ?? "App";

		public UIColor TintColor {
			get {
				return Theme.Current.TintColor;
			}
		}

		public static DocumentAppDelegate Shared { get; private set; }

		protected static IFileSystem ActiveFileSystem { get { return FileSystemManager.Shared?.ActiveFileSystem; } }

		public static bool IsPhone { get { return UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone; } }

		public IDocumentAppSettings Settings {
			get;
			private set;
		}

		protected virtual IDocumentAppSettings CreateSettings ()
		{
			return new DocumentAppSettings (NSUserDefaults.StandardUserDefaults);
		}

		public override bool FinishedLaunching (UIApplication application, NSDictionary launchOptions)
		{
			Shared = this;

			if (App == null) {
				throw new ApplicationException ("You must set the App property before calling FinishedLaunching");
			}

			useDocumentBrowser = App.UseDocumentBrowser;

			//
			// Initialize the caches
			//
			try {
				var docsDir = Environment.GetFolderPath (Environment.SpecialFolder.MyDocuments);
				var cachesDir = Path.GetFullPath (Path.Combine (docsDir, "../Library/Caches"));
				ThumbnailCache = new ImageCache (Path.Combine (cachesDir, "Thumbnails"));
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			//
			// Pay attention to the culture
			//
			try {
				UpdateCurrentCulture ();
				NSLocale.Notifications.ObserveCurrentLocaleDidChange ((s, e) => UpdateCurrentCulture ());
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			//
			// Learn about the device
			//
			try {
				DeviceFileSystemProvider.DeviceName = UIDevice.CurrentDevice.Name;
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			//
			// Load the settings
			//
			try {
				Settings = CreateSettings ();
				Settings.RunCount++;
				//			Console.WriteLine ("RUN COUNT = " + Settings.RunCount);
			}
			catch (Exception ex) {
				Log.Error (ex);
			}


			//
			// Apply the theme
			//
			try {
				WhiteTheme.IsModern = true;

				UpdateTheme ();

			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			if (Settings.IsFirstRun () && !string.IsNullOrEmpty (App.AutoOpenDocumentPath))
				Settings.LastDocumentPath = App.AutoOpenDocumentPath;

			if (!useDocumentBrowser) {

				OpenedDocIndex = -1;

				//
				// Load the MRU
				//
				mru.InitializeMRU ();
			}

			//
			// Load the review nagging
			//
			try {
				if (App.NagForReviews) {
					ReviewNagging = new ReviewNagging ();
				}
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			//
			// In-app Purchases
			//
			try {
				if (App.IsPatronSupported || App.HasTips || App.HasPro) {
					if (Settings.IsPatron) {
						Settings.IsPatron = DateTime.UtcNow <= Settings.PatronEndDate;
					}
					StoreManager.Shared.PurchasingActions.Add (HandlePurchasingAsync);
					StoreManager.Shared.CompletionActions.Add (HandlePurchaseCompletionAsync);
					StoreManager.Shared.FailActions.Add (HandlePurchaseFailAsync);
				}
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			//
			// Start in app purchase data
			//
			try {
				StoreKit.SKPaymentQueue.DefaultQueue.AddTransactionObserver (StoreManager.Shared);
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			//
			// The UI is constructed when the scene connects (ConnectScene)
			//
			return true;
		}

		bool sceneConnectedBefore = false;

		/// <summary>
		/// Builds the UI in the app's window scene. The system can disconnect a background scene
		/// and reconnect it later in the same process, so this can run more than once.
		/// </summary>
		internal void ConnectScene (UIWindowScene windowScene, UISceneConnectionOptions connectionOptions)
		{
			var isFirstConnection = !sceneConnectedBefore;
			sceneConnectedBefore = true;

			//
			// Construct the UI
			//
			window = new UIWindow (windowScene);

			if (useDocumentBrowser) {
				var utis = App.ContentTypes.ToArray ();
				docBrowser = new UIDocumentBrowserViewController (utis) {
					AllowsPickingMultipleItems = false,
					Delegate = new DocumentsBrowserDelegate (App),
					BrowserUserInterfaceStyle = DarkMode ? UIDocumentBrowserUserInterfaceStyle.Dark : UIDocumentBrowserUserInterfaceStyle.Light,
				};
				var settingsImage = UIImage.FromBundle ("Settings.png");
				if (settingsImage != null) {
					settingsBtn = new UIBarButtonItem (settingsImage, UIBarButtonItemStyle.Plain, HandleSettings);
				}
				else {
					settingsBtn = new UIBarButtonItem ("Settings".Localize (), UIBarButtonItemStyle.Plain, HandleSettings);
				}
				var galleryImage = UIImage.FromBundle ("Gallery.png");
				if (galleryImage != null) {
					galleryBtn = new UIBarButtonItem (galleryImage, UIBarButtonItemStyle.Plain, HandleSettings);
				}
				else {
					galleryBtn = new UIBarButtonItem ("Gallery".Localize (), UIBarButtonItemStyle.Plain, HandleGallery);
				}
				patronBtn = new UIBarButtonItem ("Support " + App.Name, UIBarButtonItemStyle.Plain, HandlePatron);

				UpdateBrowserToolbar (false);

				try {
					OnDocumentBrowserCreated (docBrowser);
				}
				catch (Exception ex) {
					Log.Error (ex);
				}

				window.BackgroundColor = Theme.Current.DocumentBackgroundColor;
			}
			else {
				try {
					var docList = CreateDirectoryViewController ("");
					docListNav = CreateDocumentsNavigationController (docList);
					docListNav.NavigationBar.BarStyle = Theme.NavigationBarStyle;
					docListNav.ToolbarHidden = false;
					Theme.Apply (docListNav);
				}
				catch (Exception ex) {
					Log.Error (ex);
				}
			}

			try {
				window.TintColor = TintColor;
				SetRootViewController ();
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			window.MakeKeyAndVisible ();

			//
			// Launch actions arrive with the scene rather than in launchOptions
			//
			var scitem = connectionOptions?.ShortcutItem;
			var launchUrl = connectionOptions?.UrlContexts?.ToArray ().FirstOrDefault ()?.Url;

			if (useDocumentBrowser) {
				uiInitialized = true;
				if (FileSystemManager.Shared != null)
					FileSystemManager.Shared.ActiveFileSystem = new DeviceFileSystem ();
				var browser = docBrowser;
				var del = browser?.Delegate as DocumentsBrowserDelegate;

				// Don't reopen the last document when launched to open something else
				var openingOther = false;
				try {
					if (launchUrl is not null) {
						openingOther = HandleOpenUrl (launchUrl);
					}
					if (scitem is not null) {
						openingOther = true;
						HandleShortcutItemAsync (scitem).ContinueWith (t => {
							if (t.IsFaulted)
								Log.Error (t.Exception);
						});
					}
				}
				catch (Exception ex) {
					Log.Error (ex);
				}

				if (isFirstConnection && ShouldRestoreDocs ()) {
					RestoreDocumentation ().ContinueWith (t => {
						if (!t.IsFaulted && !openingOther)
							BeginInvokeOnMainThread (() =>
								del?.PresentLastDocument (browser, false));
					});
				}
				else if (!openingOther) {
					del?.PresentLastDocument (browser, false);
				}
			}
			else if (isFirstConnection) {
				if (launchUrl is not null) {
					HandleOpenUrl (launchUrl);
				}
				//
				// Init the file system
				//
				try {
					var uiSync = TaskScheduler.FromCurrentSynchronizationContext ();
					initFileSystemTask = InitFileSystem ();

					initFileSystemTask.ContinueWith (async t => {
						if (!t.IsFaulted) {
							App.OnFileSystemInitialized ();
							try {
#pragma warning disable 4014
								CurrentDocumentListController.LoadDocs ().ContinueWith (tt => {
									if (tt.IsFaulted) {
										Log.Error (tt.Exception);
									}
								});
#pragma warning restore 4014
							}
							catch (Exception ex) {
								Log.Error (ex);
							}
							try {
								if (scitem != null) {
									await HandleShortcutItemAsync (scitem);
								}
							}
							catch (Exception ex) {
								Log.Error (ex);
							}
						}
						else {
							Debug.WriteLine (t.Exception);
						}
					}, uiSync);
				}
				catch (Exception ex) {
					Log.Error (ex);
				}
			}
		}

		/// <summary>
		/// Saves and closes the open document when the scene goes away, without forgetting it,
		/// so it reopens if the scene reconnects.
		/// </summary>
		internal async Task DisconnectSceneAsync ()
		{
			if (docBrowser?.Delegate is DocumentsBrowserDelegate del) {
				await del.CloseDocumentForSceneDisconnectAsync ();
			}
		}

		/// <summary>
		/// Called each time the document browser is created, so apps can customize it.
		/// </summary>
		protected virtual void OnDocumentBrowserCreated (UIDocumentBrowserViewController browser)
		{
		}

		static async Task HandlePurchasingAsync (StoreKit.SKPaymentTransaction t)
		{
			var pid = t.Payment.ProductIdentifier;
			if (pid.Contains(".tip."))
			{
			}
			else if (pid.Contains(".pro."))
			{
				await ProForm.HandlePurchasingAsync(t);
			}
			else
			{
			}
		}

		static async Task HandlePurchaseCompletionAsync (StoreKit.SKPaymentTransaction t)
		{
			var pid = t.Payment.ProductIdentifier;
			if (pid.Contains(".tip."))
			{
				await TipJarForm.HandlePurchaseCompletionAsync(t);
			}
			else if (pid.Contains(".pro."))
			{
				await ProService.Shared.HandlePurchaseCompletionAsync(t);
				await ProForm.HandlePurchaseCompletionAsync(t);
			}
			else
			{
				await PatronForm.HandlePurchaseCompletionAsync(t);
			}
		}

		static Task HandlePurchaseFailAsync (StoreKit.SKPaymentTransaction t)
		{
			if (t.Payment.ProductIdentifier.Contains (".tip.")) {
				return TipJarForm.HandlePurchaseFailAsync (t);
			}
			else if (t.Payment.ProductIdentifier.Contains (".pro.")) {
				return ProForm.HandlePurchaseFailAsync (t);
			}
			return PatronForm.HandlePurchaseFailAsync (t);
		}

		void UpdateBrowserToolbar (bool animated)
		{
			try {
				var appdel = this;

				var items = new List<UIBarButtonItem> ();

				items.Add (settingsBtn);

				if (appdel.App.HasGallery) {
					items.Add (new UIBarButtonItem (UIBarButtonSystemItem.FlexibleSpace));
					items.Add (galleryBtn);
				}

				var needsPatronBar = false;
				if (appdel.App.IsPatronSupported) {
					needsPatronBar = !appdel.Settings.IsPatron;
				}
				if (needsPatronBar) {
					items.Add (new UIBarButtonItem (UIBarButtonSystemItem.FlexibleSpace));
					items.Add (patronBtn);
				}

				docBrowser.AdditionalLeadingNavigationBarButtonItems = items.ToArray ();
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		public async void HandlePatron (object sender, EventArgs e)
		{
			try {
				await ShowPatronAsync ();
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		void HandleSettings (object sender, EventArgs e)
		{
			var sc = CreateSettingsForm ();
			var nc = new UINavigationController (sc);
			Theme.Current.Apply (nc);
			nc.ModalPresentationStyle = UIModalPresentationStyle.Popover;
			nc.PopoverPresentationController.PermittedArrowDirections = UIPopoverArrowDirection.Up;
			nc.PopoverPresentationController.BarButtonItem = settingsBtn;
			docBrowser.PresentViewController (nc, true, null);
		}

		UINavigationController galleryNC = null;

		void HandleGallery (object sender, EventArgs e)
		{
			if (galleryNC is not UINavigationController nc)
			{
				var vc = new GalleryViewController(App.GalleryUrl, new System.Text.RegularExpressions.Regex(App.GalleryDownloadUrlPattern));
				nc = new UINavigationController(vc);
				vc.DownloadUrl += async urlAndMatch =>
				{
					try
					{
						var url = urlAndMatch.Item1;
						var name = url.LastPathComponent.Replace('_', ' ');
						var path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
						var fileUrl = NSUrl.FromFilename(path);
						var dataTask = Task.Run(() =>
						{
							var d = NSData.FromUrl(url);
							d.Save(fileUrl, atomically: true);
						});
						await nc.DismissViewControllerAsync(true);
						await dataTask;
						if (docBrowser?.Delegate is Praeclarum.UI.DocumentsBrowserDelegate del)
						{
							del.PresentDocument(docBrowser, fileUrl, true);
						}
					}
					catch (Exception ex)
					{
						Log.Error(ex);
					}
				};
			}

			galleryNC = nc;
			Theme.Current.Apply (nc);
			nc.ModalPresentationStyle = UIModalPresentationStyle.PageSheet;
			docBrowser.PresentViewController (nc, true, null);
		}

		protected virtual UINavigationController CreateDocumentsNavigationController (DocumentsViewController docList)
		{
			return new DocumentsNavigationController (docList);
		}

		public override void WillTerminate (UIApplication application)
		{
			StoreKit.SKPaymentQueue.DefaultQueue.RemoveTransactionObserver (StoreManager.Shared);
		}

		Task initFileSystemTask;

		public Theme Theme { get { return Praeclarum.UI.Theme.Current; } set { SetTheme (value); } }

		public bool DarkMode {
			get {
				if (ios13) {
					try {
						var c = Theme.SystemLabelColor;
						c.GetRGBA (out var r, out var g, out var b, out var a);
						return r > 0.5f;
					}
					catch (Exception ex) {
						Log.Error (ex);
					}
				}
				return Settings.DarkMode;
			}
		}

		public void UpdateTheme ()
		{
			SetTheme (DarkMode ? (Theme)new DarkTheme () : new LightTheme ());
		}

		protected virtual void SetTheme (Theme newTheme)
		{
			Theme.Current = newTheme;
			if (window != null)
				window.TintColor = newTheme.TintColor;

			newTheme.Apply ();
			if (docBrowser != null) {
				if (DarkMode) {
					docBrowser.BrowserUserInterfaceStyle = UIDocumentBrowserUserInterfaceStyle.Dark;
				}
				else {
					docBrowser.BrowserUserInterfaceStyle = UIDocumentBrowserUserInterfaceStyle.Light;
				}
			}
			UpdateFonts ();
		}

		protected UINavigationController docListNav;
		protected UINavigationController detailNav;

		protected UIDocumentBrowserViewController docBrowser;
		protected UIBarButtonItem settingsBtn;
		protected UIBarButtonItem galleryBtn;
		protected UIBarButtonItem patronBtn;

		protected virtual void SetRootViewController ()
		{
		}

		protected virtual void UpdateFonts ()
		{
		}

		protected virtual Task OpenUrlAsync (NSUrl url)
		{
			return Task.FromResult (0);
		}

		internal async Task HandleShortcutItemAsync (UIApplicationShortcutItem scitem)
		{
			switch (scitem.Type) {
				case "new": {
						await AddAndOpenNewDocument ();
					}
					break;
				case "open": {
						var path = scitem.UserInfo["path"].ToString ();
						var fsId = scitem.UserInfo["fsId"].ToString ();
						if (FileSystem.Id != fsId) {
							var fs = FileSystemManager.Shared.ChooseFileSystem (fsId);
							await SetFileSystemAsync (fs, false);
						}
						await OpenDocument (path, false);
					}
					break;
			}
		}

		void OpenPendingUrl (NSTimer obj)
		{
			try {
				OpenPendingUrlAsync ().ContinueWith (t => {
					if (t.IsFaulted)
						Console.WriteLine ();
				});
			}
			catch (Exception ex) {
				Console.WriteLine ("OpenPendingUrl failed", ex);
			}
		}

		async Task OpenPendingUrlAsync ()
		{
			var url = pendingUrl;
			pendingUrl = null;

			if (url != null) {
				if (initFileSystemTask != null)
					await initFileSystemTask;
				await OpenUrlAsync (url);
			}
		}

		bool uiInitialized = false;
		NSUrl pendingUrl = null;

		internal void SceneDidEnterBackground ()
		{
			try {
				var ed = CurrentDocumentEditor;
				if (ed != null) {
					ed.DidEnterBackground ();
				}
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		internal void SceneWillEnterForeground ()
		{
			try {
				UpdateFonts ();
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			try {
				var ed = CurrentDocumentEditor;
				if (ed != null) {
					ed.WillEnterForeground ();
				}
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

#if !NO_DROPBOX
		bool HandleDropboxUrl (NSUrl url)
		{
			var session = DropboxSession.SharedSession;
			if (session != null && session.HandleOpenUrl (url) && session.IsLinked) {
				var fman = FileSystemManager.Shared;
				var fs = fman.FileSystems.OfType<DropboxFileSystem> ().FirstOrDefault (x => x.UserId == session.AccountId);
				if (fs != null) {
					Debug.WriteLine ("Dropbox: Existing account detected!");
				}
				else {
					Debug.WriteLine ("Dropbox: App linked successfully!");
					fs = new DropboxFileSystem (session);
					FileSystemManager.Shared.Add (fs);
				}
				if (DropboxFileSystemProvider.AddCompletionSource != null) {
					DropboxFileSystemProvider.AddCompletionSource.SetResult (fs);
					DropboxFileSystemProvider.AddCompletionSource = null;
				}
				if (fs.IsAvailable) {
					SetFileSystemAsync (fs, true).ContinueWith (t => {
						if (t.IsFaulted) {
							Debug.WriteLine (t.Exception);
						}
					});
				}
				return true;
			}
			return false;
		}
#endif

		internal bool HandleOpenUrl (NSUrl url)
		{
#if !NO_DROPBOX
			try {
				if (HandleDropboxUrl (url))
					return true;
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
#endif
			try {
				if (url.Scheme == App.UrlScheme || url.Scheme == "file") {
					// Ignore pending operation
					Settings.LastDocumentPath = "";

					pendingUrl = url;
					if (uiInitialized) {
						OpenPendingUrl (null);
					}
					return true;
				}
			}
			catch (Exception ex) {
				Log.Error (ex);
			}

			return false;
		}

		protected string GetPathFromTitle (string rawTitle)
		{
			var title = (rawTitle ?? "").Trim ().Replace ("/", "-").Replace ("?", "-").Replace ("*", "-").Replace (":", "-");

			var baseName = Path.GetFileNameWithoutExtension (title);

			var ext = Path.GetExtension (title);

			if (string.IsNullOrEmpty (ext))
				ext = "." + App.DefaultExtension;

			return Path.Combine (
				CurrentDocumentListController.Directory,
				baseName + ext);
		}

		protected static string GetPathFromRawPath (string rawPath)
		{
			var path = rawPath.Trim ();

			var ext = Path.GetExtension (path);

			if (string.IsNullOrEmpty (ext)) {
				ext = "." + Shared.App.DefaultExtension;
				var baseName = Path.GetFileNameWithoutExtension (path);
				var dir = Path.GetDirectoryName (path);
				return Path.Combine (dir, baseName + ext);
			}

			return path;
		}

		async Task InitializeFileSystemAsync (IFileSystem fs)
		{
			if (fs.FileExtensions.Count > 0)
				return;

			fs.FileExtensions.Clear ();
			foreach (var f in App.FileExtensions) {
				fs.FileExtensions.Add (f);
			}

			await fs.Initialize ();
		}

		public async Task SetFileSystemAsync (IFileSystem newFileSystem, bool animated)
		{
			if (newFileSystem == null || newFileSystem == ActiveFileSystem)
				return;

			Settings.UseCloud = newFileSystem is CloudFileSystem;
			Settings.FileSystem = newFileSystem.Id;

			await InitializeFileSystemAsync (newFileSystem);

			if (ActiveFileSystem != null) {
				ActiveFileSystem.FilesChanged -= HandleFilesChanged;
			}

			FileSystemManager.Shared.ActiveFileSystem = newFileSystem;
			newFileSystem.FilesChanged += HandleFilesChanged;

			await CreateDocListHierarchy (Settings.GetWorkingDirectory (newFileSystem), animated);
		}

		bool firstHierarchy = true;

		async Task CreateDocListHierarchy (string dir, bool animated)
		{
			var fs = FileSystemManager.Shared.ActiveFileSystem;


			if (dir.Length > 0 && dir[0] != '/')
				dir = "/" + dir;

			var dirs = dir.Split (Path.DirectorySeparatorChar);

			var oldVcs = docListNav.ViewControllers.Where (x => !(x is DocumentsViewController)).ToList ();

			var newVcs = new List<UIViewController> ();

			var p = "";

			foreach (var d in dirs) {
				p = Path.Combine (p, d);
				var dlist = CreateDirectoryViewController (p);
				newVcs.Add (dlist);
			}

			newVcs.AddRange (oldVcs);
			docListNav.SetViewControllers (newVcs.ToArray (), animated);

			uiInitialized = true;

			if (firstHierarchy) {
				firstHierarchy = false;

				if (pendingUrl != null) {
					NSTimer.CreateScheduledTimer (0.1, OpenPendingUrl);
				}
				else {
					await OpenLastDocument ();
				}
			}

		}

		bool openedLastDocument = false;

		async Task OpenLastDocument ()
		{
			var lastPath = Settings.LastDocumentPath;

			if (lastPath.StartsWith ("file://", StringComparison.Ordinal) && !App.UseDocumentBrowser) {
				lastPath = "";
				Settings.LastDocumentPath = lastPath;
			}

			if (string.IsNullOrEmpty (lastPath)) {
				openedLastDocument = true;
				return;
			}

			openedLastDocument |= await OpenDocument (lastPath, false);
		}

		public async Task<bool> OpenDocument (string path, bool animated)
		{
			if (string.IsNullOrEmpty (path))
				return false;

			var fileDir = Path.GetDirectoryName (path);
			if (fileDir == "/")
				fileDir = "";

			var dl = CurrentDocumentListController;

			if (dl.Directory != fileDir) {
				await CreateDocListHierarchy (fileDir, animated);
				dl = CurrentDocumentListController;
			}

			// Incase we just created the file, try to refresh for it
			// Still doesn't work for iCloud :-(
			await FileSystem.Sync (TimeSpan.FromSeconds (10));
			await dl.LoadDocs ();

			var i = dl.Docs.FindIndex (x => x.File.Path == path);
			if (i >= 0) {
				await OpenDocument (i, animated);
				return true;
			}
			else {
				Console.WriteLine ("Could not open '{0}' because it could not be found", path);
			}

			return false;
		}

		public IFileSystem FileSystem {
			get { return ActiveFileSystem; }
		}

		protected string DropboxSyncKey = "";
		protected string DropboxSyncSecret = "";
		protected bool DropboxAppFolder = true;

		async Task InitFileSystem ()
		{
			Console.WriteLine ("Initializing File System");

			var fsman = FileSystemManager.Shared;

			if (!Settings.AskedToUseCloud && CloudFileSystemProvider.CloudAvailable) {
				Settings.UseCloud = await CloudFileSystemProvider.AskToUseCloud ();
				Settings.AskedToUseCloud = true;
			}

			fsman.Add (new CloudFileSystemProvider ());

			fsman.Add (new DeviceFileSystemProvider ());

			fsman.Add (new NSUrlFileSystemProvider ());

#if !NO_DROPBOX
			try {
				fsman.Add (new DropboxFileSystemProvider (DropboxSyncKey, DropboxSyncSecret, DropboxAppFolder));
			}
			catch (Exception ex) {
				Debug.WriteLine (ex);
			}
#endif

			//
			// Choose the active file system
			//
			var lastFS = Settings.FileSystem;

			// Interpret UseCloud for v1.1 users
			if (Settings.UseCloud) {
				lastFS = fsman.FileSystems.OfType<CloudFileSystem> ().First ().Description;
				Settings.UseCloud = false;
			}

			await SetFileSystemAsync (fsman.ChooseFileSystem (lastFS), false);

			//
			// Add the docs
			//
			if (ShouldRestoreDocs ()) {
				await RestoreDocumentation ();
			}

			Console.WriteLine ("File System Initialized");
		}

		public virtual Task RestoreDocumentation ()
		{
			Settings.DocumentationVersion = Version;
			return Task.FromResult<object> (null);
		}

		bool ShouldRestoreDocs ()
		{
			return FileSystem.JustForApp && ((Settings.IsFirstRun ()) ||
				(Version != Settings.DocumentationVersion));
		}

		async void HandleFilesChanged (object sender, EventArgs e)
		{
			//			Console.WriteLine ("FILES CHANGED");

			foreach (var dl in docListNav.ViewControllers.OfType<DocumentsViewController> ()) {
				await dl.LoadDocs ();
			}

			if (!openedLastDocument) {
				await OpenLastDocument ();
			}
		}

		public string Version {
			get { return NSBundle.MainBundle.ObjectForInfoDictionary ("CFBundleVersion").ToString (); }
		}

		public DocumentsViewController CurrentDocumentListController {
			get {
				return docListNav?.ViewControllers.OfType<DocumentsViewController> ().LastOrDefault ();
			}
		}

		public UIViewController BrowserController
		{
			get
			{
				return (UIViewController)docBrowser ?? CurrentDocumentListController;
			}
		}

		public UIViewController PresenterController {
			get {
				var vc = BrowserController;
				var pvc = vc.PresentedViewController;
				while (pvc != null)
				{
					vc = pvc;
					pvc = vc.PresentedViewController;
				}
				return vc;
			}
		}

		public IDocumentEditor CurrentDocumentEditor {
			get {
				var vcs = (detailNav ?? docListNav ?? (BrowserController?.PresentedViewController as UINavigationController))?.ViewControllers;
				return vcs?.OfType<IDocumentEditor> ().LastOrDefault ();
			}
		}

		List<DocumentReference> Docs {
			get {
				var c = CurrentDocumentListController;
				return c != null ? c.Docs : new List<DocumentReference> ();
			}
		}

		string openedDocPath = null;

		public string OpenedDocPath { get { return openedDocPath; } }

		public int OpenedDocIndex {
			get {
				if (string.IsNullOrEmpty (openedDocPath))
					return -1;

				for (var i = 0; i < Docs.Count; i++)
					if (Docs[i].File.Path == openedDocPath)
						return i;

				return -1;
			}
			set {
				if (0 <= value && value < Docs.Count)
					openedDocPath = Docs[value].File.Path;
				else
					openedDocPath = null;
			}
		}

		void InvalidateThumbnail (IFile file, bool deleteThumbnail, bool reloadThumbnail)
		{
			if (deleteThumbnail) {
				ThumbnailCache.RemoveImage (GetThumbnailKey (file, Theme), removeFromDisk: true);
			}

			if (reloadThumbnail) {
				var docIndex = Docs.FindIndex (x => x.File.Path == file.Path);
				if (docIndex >= 0) {
					CurrentDocumentListController.UpdateDocument (docIndex);
				}
			}
		}

		public async Task CloseDocumentEditor (IDocumentEditor editor, bool unbindUI, bool deleteThumbnail, bool reloadThumbnail)
		{
			var docRef = editor.DocumentReference;
			if (docRef == null)
				return;

			var doc = docRef.Document;
			if (doc == null)
				return;

			Debug.WriteLine ("CLOSE " + docRef.File.Path);

			if (!doc.IsOpen)
				return;
			docRef.IsNew = false;

			Settings.LastDocumentPath = "";

			try {
				await docRef.Close ();

				editor.UnbindDocument ();
				if (unbindUI) {
					editor.UnbindUI ();
				}

				InvalidateThumbnail (docRef.File, deleteThumbnail: deleteThumbnail, reloadThumbnail: reloadThumbnail);

			}
			catch (Exception ex) {
				Debug.WriteLine (ex);
			}
		}

		async Task CloseOpenedDoc (bool reloadThumbnail = true)
		{
			OpenedDocIndex = -1;
			var oldEditor = CurrentDocumentEditor;
			if (oldEditor != null) {
				await CloseDocumentEditor (oldEditor, unbindUI: true, deleteThumbnail: true, reloadThumbnail: reloadThumbnail);
			}
		}

		public bool CanOpen (int docIndex)
		{
			var ds = Docs;

			if (docIndex < 0 || docIndex >= ds.Count)
				return false;

			var docRef = ds[docIndex];
			return !docRef.File.IsDirectory;
		}

		public void OpenDirectory (int docIndex, bool animated)
		{
			var d = Docs[docIndex];

			var dlist = CreateDirectoryViewController (d.File.Path);

			docListNav.PushViewController (dlist, animated);
		}

		protected virtual DocumentsViewController CreateDirectoryViewController (string path)
		{
			return new DocumentsViewController (path, DocumentsViewMode.List);
		}

		public async Task OpenDocument (int docIndex, bool animated)
		{
			if (docIndex == OpenedDocIndex)
				return;

			if (!CanOpen (docIndex))
				return;

			var advance = docIndex > OpenedDocIndex;

			//
			// Close the doc
			//
			await CloseOpenedDoc ();

			//
			// Create the new editor
			//
			var docRef = Docs[docIndex];
			//			Debug.WriteLine ("CREATING EDITOR C");
			var newEditor = App.CreateDocumentEditor (docIndex, Docs);
			if (newEditor == null)
				throw new ApplicationException ("CreateDocumentEditor must return an editor");
			var newEditorVC = (UIViewController)newEditor;

			//
			// Show the doc in the list
			//
			OpenedDocIndex = docIndex;
			CurrentDocumentListController.SetOpenedDocument (docIndex, animated);
			DismissSheetsAndPopovers (animated);

			//
			// Show the editor
			//
			ShowEditor (docIndex, advance, animated, newEditorVC);

			lastOpenTime = DateTime.UtcNow;

			//
			// Load the file
			//
			try {

				await docRef.Open ();
				newEditor.BindDocument ();

			}
			catch (Exception ex) {
				ShowErrorAndExit (ex);
			}

			//
			// Save it to the MRU
			//
			try {
				mru.AddToMRU (FileSystem, docRef);
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		protected virtual void ShowEditor (int docIndex, bool advance, bool animated, UIViewController newEditorVC)
		{
		}

		void ShowErrorAndExit (Exception exception)
		{
			try {
				Log.Error (exception);

				Exception ex = exception;
				while (ex.InnerException != null)
					ex = ex.InnerException;

				ShowAlert ("Cannot Open", ex.Message, async () => {
					try {
						await CloseOpenedDoc ();
					}
					catch (Exception ex2) {
						Log.Error (ex2);
					}
				});

			}
			catch (Exception exx) {
				Log.Error (exx);
			}
		}

		protected DateTime lastOpenTime = DateTime.UtcNow;

		protected virtual PForm CreateSettingsForm ()
		{
			return new PForm ("Settings");
		}

		public void ShowSettings (UIViewController controller)
		{
			if (DismissSheetsAndPopovers ()) {
				return;
			}

			var pform = CreateSettingsForm ();

			var n = new UINavigationController (pform);
			n.NavigationBar.BarStyle = Theme.NavigationBarStyle;
			n.ModalPresentationStyle = UIModalPresentationStyle.FormSheet;
			controller.PresentViewController (n, true, null);
		}

		public void ShowStorage (UIViewController controller)
		{
			if (DismissSheetsAndPopovers ()) {
				return;
			}

			var pform = new StorageForm ();

			var n = new UINavigationController (pform);
			n.NavigationBar.BarStyle = Theme.NavigationBarStyle;
			n.ModalPresentationStyle = UIModalPresentationStyle.FormSheet;
			controller.PresentViewController (n, true, null);
		}

		protected virtual string GetNewDocumentText ()
		{
			return "";
		}

		public string CurrentDirectory {
			get {
				var c = CurrentDocumentListController;
				return c != null ? c.Directory : "";
			}
		}

		public async Task AddAndOpenNewDocument ()
		{
			var directory = CurrentDirectory;

			ReviewNagging?.RegisterPositiveAction ();

			if (docBrowser is { } db && db.Delegate is Praeclarum.UI.DocumentsBrowserDelegate del)
			{
				await del.CreateAndPresentNewDocumentAsync (db);
			}
			else
			{
				var text = GetNewDocumentText ();
				await CreateAndOpenDocRef (directory, dir => DocumentReference.New (
					dir,
					App.DocumentBaseName,
					App.DefaultExtension,
					ActiveFileSystem,
					App.CreateDocument,
					text));
			}
		}

		/// <summary>
		/// Creates a new document with <paramref name="create"/> in <paramref name="directory"/> and opens it.
		/// If that folder can't be written to (for example the system managed Documents/Inbox folder),
		/// the document is created in the top level folder instead and the user is told.
		/// If that fails too, the user gets an error alert. Never throws.
		/// </summary>
		public async Task CreateAndOpenDocRef (string directory, Func<string, Task<DocumentReference>> create)
		{
			DocumentReference dr = null;
			string fallbackMessage = null;
			try {
				try {
					dr = await create (directory);
				}
				catch (Exception ex) when (!string.IsNullOrEmpty (directory)) {
					Log.Error ("Failed to create document in " + directory, ex);
					dr = await create ("");
					fallbackMessage = $"The {App.DocumentBaseName.ToLowerInvariant ()} could not be created in “{Path.GetFileName (directory)}” so it was created in the top folder instead.";
				}
			}
			catch (Exception ex) {
				Log.Error ("Failed to create document", ex);
				var message = ex is UnauthorizedAccessException ?
					$"{AppName} does not have permission to save files here." :
					ex.Message;
				ShowAlert ("Unable to Create " + App.DocumentBaseName, message);
				return;
			}

			try {
				await AddAndOpenDocRef (dr);
			}
			catch (Exception ex) {
				Log.Error ("Failed to open new document", ex);
				ShowAlert ("Unable to Open " + App.DocumentBaseName, ex.Message);
				return;
			}

			if (fallbackMessage != null)
				ShowAlert ("Folder Is Read-only", fallbackMessage);
		}

#pragma warning disable 1998
		public async Task ImportAndOpenDocument (UIBarButtonItem addButton)
		{
			DismissSheetsAndPopovers ();

			var utis = App.ContentTypes.ToArray ();
			var picker = new UIDocumentPickerViewController (utis, UIDocumentPickerMode.Import);

			if (picker.PopoverPresentationController != null) {
				picker.PopoverPresentationController.BarButtonItem = addButton;
			}

			picker.DidPickDocumentAtUrls += Picker_DidPickDocumentAtUrls;
			picker.AllowsMultipleSelection = false;

			var presenter = docListNav.TopViewController;

			presenter.PresentViewController (picker, true, null);
		}
#pragma warning restore 1998

		async void Picker_DidPickDocument (object sender, UIDocumentPickedEventArgs e)
		{
			try {
				await PickUrlAsync (e.Url);
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		async void Picker_DidPickDocumentAtUrls (object sender, UIDocumentPickedAtUrlsEventArgs e)
		{
			try {
				await PickUrlAsync (e.Urls.First ());
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		async Task PickUrlAsync (NSUrl url)
		{
			var name = Path.GetFileNameWithoutExtension (url.Path);

			var directory = CurrentDirectory;

			var text = await Task.Run (() => {
				using (var d = NSData.FromUrl (url)) {
					using (var r = new StreamReader (d.AsStream ())) {
						return r.ReadToEnd ();
					}
				}
			});

			await CreateAndOpenDocRef (directory, dir => DocumentReference.New (
				dir,
				name,
				App.DefaultExtension,
				ActiveFileSystem,
				App.CreateDocument,
				text));

		}

		public bool ShowAddFromClipboard { get; set; }

		public void ShowAddUI (UIBarButtonItem addButton, bool dup, bool folder)
		{
			if (DismissSheetsAndPopovers ()) {
				return;
			}

			var directory = CurrentDocumentListController.Directory;

			if (!ActiveFileSystem.IsWritable)
				return;

			var form = new Form {
				new FormAction (
					"New " + App.DocumentBaseName,
					SafeAsyncAction ("New " + App.DocumentBaseName, AddAndOpenNewDocument)),
			};

			if (ShowAddFromClipboard) {
				form.Add (new FormAction (
					"From Clipboard",
					SafeAsyncAction ("From Clipboard", () => {
						var text = GetNewDocumentText () + GetPasteboardText ();
						return CreateAndOpenDocRef (directory, dir => DocumentReference.New (
							dir,
							App.DocumentBaseName,
							App.DefaultExtension,
							ActiveFileSystem,
							App.CreateDocument,
							text));
					})));
			}

			var odi = OpenedDocIndex;
			var source = (dup && 0 <= odi && odi < Docs.Count) ?
						 Docs[odi] :
						 null;
			if (source != null) {
				form.Add (new FormAction (
					"Duplicate",
					SafeAsyncAction ("Duplicate", () => CreateAndOpenDocRef (
						Path.GetDirectoryName (source.File.Path),
						dir => source.Duplicate (ActiveFileSystem, dir)))));
			}

			if (folder && GetDirectoryDepth (directory) < ActiveFileSystem.MaxDirectoryDepth) {
				form.Add (new FormAction (
					"Create Folder",
					AddFolder));
			}

			form.Add (new FormAction (
					"Import...",
					SafeAsyncAction ("Import", () => ImportAndOpenDocument (addButton))));

			if (form.Count > 1) {
				form.Title = "Add";

				var actions = form.OfType<FormAction> ()
					.Select (a => (a.Title, UIAlertActionStyle.Default, (Action)a.Execute))
					.Append (("Cancel", UIAlertActionStyle.Cancel, (Action)null))
					.ToArray ();
				ShowActionSheet (form.Title, addButton, actions);
			}
			else {
				((FormAction)form[0]).Execute ();
			}
		}

		static int GetDirectoryDepth (string directory)
		{
			var depth = 0;

			try {
				var path = directory;
				while (!string.IsNullOrEmpty (path)) {
					path = Path.GetDirectoryName (path);
					depth++;
				}
			}
			catch (Exception ex) {
				Debug.WriteLine (ex);
			}

			return depth;
		}

		static string GetPasteboardText ()
		{
			try {
				var pb = UIPasteboard.General;
				var ss = pb.Strings;
				if (ss == null || ss.Length < 1)
					return null;
				return ss[0];
			}
			catch (Exception) {
				return null;
			}
		}

		public static async Task<string> ValidateNewName (string dir, string t, string existingName)
		{
			if (t == existingName)
				return null;
			if (t.IndexOfAny (new[] { '/', '\\', '*', '?' }) >= 0)
				return "Name cannot contain /, \\, ?, nor *.";
			var fs = FileSystemManager.Shared.ActiveFileSystem;
			foreach (var ext in fs.FileExtensions) {
				if (await fs.FileExists (Path.Combine (dir, t + "." + ext)))
					return "Name already used. Please enter something different.";
			}
			return null;
		}

		void AddFolder ()
		{
			var dir = CurrentDirectory;

			var c = new TextInputController {
				Title = "Create Folder",
				InputText = "",
				Hint = "Enter the name of the new folder.",
				ValidateFunc = n => ValidateNewName (dir, n, null),
			};

			var presenter = docListNav.TopViewController;

			var nc = new UINavigationController (c);
			nc.NavigationBar.BarStyle = Theme.NavigationBarStyle;
			nc.ModalPresentationStyle = UIModalPresentationStyle.FormSheet;

			c.Cancelled += (sender, e) => nc.DismissViewController (true, null);
			c.Done += async (sender, e) => {
				nc.DismissViewController (true, null);

				try {
					var newDirName = c.InputText;
					var dl = CurrentDocumentListController;
					var path = Path.Combine (dl.Directory, newDirName);

					if (await FileSystem.CreateDirectory (path)) {
						docListNav.PushViewController (CreateDirectoryViewController (path), false);
					}
					else {
						ShowAlert ("Error", FileSystem.Id + " failed to create the folder.");
					}

				}
				catch (Exception ex) {
					Debug.WriteLine (ex);
				}
			};

			presenter.PresentViewController (nc, true, null);
		}

		protected async Task OpenPath (string path)
		{
			var fileDir = Path.GetDirectoryName (path);
			if (fileDir == "/")
				fileDir = "";

			var dl = CurrentDocumentListController;

			if (dl.Directory != fileDir) {

				OpenedDocIndex = -1; // Make sure we don't clash indices

				await CreateDocListHierarchy (fileDir, true);
				dl = CurrentDocumentListController;

			}

			// Make sure we loaded some docs
			await dl.LoadDocs ();

			//
			// Hopefully find it in the new list
			//
			var index = dl.Docs.FindIndex (x => x.File.Path == path);

			//
			// If it is, open it
			//
			if (index >= 0) {
				await OpenDocument (index, true);
			}
			else {
				Console.WriteLine ("Document list does not contain " + path);
			}
		}

		void AddDocRef (DocumentReference dr)
		{
			CurrentDocumentListController.InsertDocument (0, dr);
		}

		public async Task AddAndOpenDocRef (DocumentReference dr)
		{
			var fileDir = Path.GetDirectoryName (dr.File.Path);
			if (fileDir == "/")
				fileDir = "";

			var dl = CurrentDocumentListController;

			if (dl.Directory != fileDir) {

				OpenedDocIndex = -1; // Make sure we don't clash indices

				// Not animated: the editor is shown right after, and UIKit drops
				// navigation stack changes made while a transition is running.
				await CreateDocListHierarchy (fileDir, false);
				dl = CurrentDocumentListController;

			}

			dl.InsertDocument (0, dr);

			await OpenDocument (0, true);
		}

		public async Task<bool> MoveDocuments (IFile[] files, UIBarButtonItem duplicateButton, UIViewController fromViewController)
		{
			if (DismissSheetsAndPopovers ())
				return false;

			if (files.Length == 0)
				return false;

			//
			// Make sure all the file systems are initialized
			//
			foreach (var fs in FileSystemManager.Shared.FileSystems) {
				await InitializeFileSystemAsync (fs);
			}

			//
			// Find where we're supposed to move to
			//
			var tcs = new TaskCompletionSource<bool> ();

			var form = new MoveDocumentsForm {
				Title = "Move " + DescribeFiles (files) + " to",
				AutoCancelButton = true,
				AutoDoneButton = false,
			};
			form.Dismissed += tcs.SetResult;
			var formNav = new UINavigationController (form) {
				ModalPresentationStyle = UIModalPresentationStyle.FormSheet,
			};
			formNav.NavigationBar.BarStyle = Theme.NavigationBarStyle;
			await fromViewController.PresentViewControllerAsync (formNav, true);

			var shouldMove = await tcs.Task;

			if (!shouldMove)
				return false;

			//
			// Skip the move?
			//
			if (ActiveFileSystem == form.FileSystem && CurrentDirectory == form.Directory) {
				return true;
			}

			//
			// Make sure we're not trying to move a directory into its own child
			//
			if (ActiveFileSystem == form.FileSystem) {
				if (files.Any (x => x.IsDirectory && form.Directory.StartsWith (x.Path, StringComparison.Ordinal))) {
					throw new Exception ("You cannot move a folder into one of its subfolders.");
				}
			}

			//
			// Perform the move
			//
			var list = CurrentDocumentListController;
			foreach (var f in files) {
				await MoveDoc (f, list, form.FileSystem, form.Directory, false);
			}

			//
			// Update the UI
			//
			await list.LoadDocs ();

			return true;
		}

		async Task MoveDoc (IFile file, DocumentsViewController listC, IFileSystem dest, string destDir, bool animated)
		{
			await ActiveFileSystem.MoveAsync (file, dest, destDir);
			listC.RemoveDocuments (new[] { file.Path }, animated);
		}

		public async Task<bool> DuplicateDocuments (IFile[] files, UIBarButtonItem duplicateButton)
		{
			if (DismissSheetsAndPopovers ())
				return false;

			if (files.Length == 0)
				return false;

			//
			// If there is only 1 file, just do it
			//
			if (files.Length == 1) {
				await DuplicateFile (files[0]);
				return true;
			}

			//
			// Ask if we should Dup
			//
			var tcs = new TaskCompletionSource<bool> ();

			ShowActionSheet (null, duplicateButton,
				("Duplicate " + DescribeFiles (files), UIAlertActionStyle.Default, () => tcs.TrySetResult (true)),
				("Cancel", UIAlertActionStyle.Cancel, () => tcs.TrySetResult (false)));

			if (!await tcs.Task)
				return false;

			//
			// Perform the dup
			//
			foreach (var p in files) {
				await DuplicateFile (p);
			}

			return true;
		}

		string DescribeFiles (IFile[] files)
		{
			var msg = "";
			if (files.Length == 1) {
				msg = files[0].IsDirectory ? "Folder" : App.DocumentBaseName;
			}
			else {
				var ndir = files.Count (x => x.IsDirectory);
				var ndoc = files.Length - ndir;
				var head = "";
				if (ndoc > 0) {
					msg = ndoc + " " + (ndoc > 1 ? App.DocumentBaseNamePluralized : App.DocumentBaseName);
					head = ", ";
				}
				if (ndir > 0) {
					msg += head + ndir + (ndir > 1 ? " Folders" : " Folder");
				}
			}
			return msg;
		}

		public async Task<bool> DeleteDocuments (IFile[] files, UIBarButtonItem deleteButton)
		{
			if (DismissSheetsAndPopovers ())
				return false;

			if (files.Length == 0)
				return false;

			//
			// Ask if we should delete
			//
			var tcs = new TaskCompletionSource<bool> ();

			ShowActionSheet (null, deleteButton,
				("Delete " + DescribeFiles (files), UIAlertActionStyle.Destructive, () => tcs.TrySetResult (true)),
				("Cancel", UIAlertActionStyle.Cancel, () => tcs.TrySetResult (false)));

			if (!await tcs.Task)
				return false;

			//
			// Perform the delete
			//
			try {
				await DeleteDocs (files.Select (x => x.Path).ToArray ());
				foreach (var f in files) {
					InvalidateThumbnail (f, deleteThumbnail: true, reloadThumbnail: false);
				}
			}
			catch (Exception ex) {
				Console.WriteLine (ex);
			}

			return true;
		}

		public void DeleteOpenedDocument (UIBarButtonItem deleteButton)
		{
			if (DismissSheetsAndPopovers ())
				return;

			var docIndex = OpenedDocIndex;

			var docRef = Docs[docIndex];

			ShowActionSheet (null, deleteButton,
				("Delete " + App.DocumentBaseName, UIAlertActionStyle.Destructive, DeleteIt),
				("Cancel", UIAlertActionStyle.Cancel, null));

			async void DeleteIt ()
			{
				if (docIndex >= 0) {
					await CloseOpenedDoc (reloadThumbnail: false);
				}

				await DeleteDocs (new[] { docRef.File.Path });

				if (Docs.Count > 0) {
					var newIndex = Math.Min (Docs.Count - 1, Math.Max (0, docIndex));
					await OpenDocument (newIndex, true);
				}
				else if (FileSystem.IsWritable) {
					await CreateAndOpenDocRef (CurrentDocumentListController.Directory, dir => DocumentReference.New (
						dir,
						App.DocumentBaseName,
						App.DefaultExtension,
						ActiveFileSystem,
						App.CreateDocument
					));
				}
			}
		}

		async Task DuplicateFile (IFile file)
		{
			try {
				var newFile = await ActiveFileSystem.DuplicateAsync (file);
				if (newFile != null) {
					AddDocRef (new DocumentReference (newFile, App.CreateDocument, isNew: false));
				}
			}
			catch (Exception ex) {
				Alert ("Failed to Duplicate " + file.Path, ex);
			}
		}

		async Task DeleteDocs (string[] paths)
		{
			List<string> delPaths = new List<string> ();
			foreach (var path in paths) {
				try {

					var deleted = await FileSystem.DeleteFile (path);

					if (deleted) {
						delPaths.Add (path);
						Console.WriteLine ("DELETE {0}", path);
					}
					else {
						ShowAlert (
							"Unable to Delete",
							"An error occurred while trying to delete. If the problem persists, try restarting " + App.Name + ".");
					}

				}
				catch (Exception ex) {
					Console.WriteLine (ex);
				}
			}

			CurrentDocumentListController.RemoveDocuments (delPaths.ToArray (), true);

		}

		public async Task UpdateDocListAsync ()
		{
			await CurrentDocumentListController.LoadDocs ();
		}

		public void UpdateDocListName (int docIndex)
		{
			if (docIndex < 0 || docIndex >= Docs.Count)
				return;

			CurrentDocumentListController.UpdateDocument (docIndex);
		}

		/// <summary>
		/// The action sheet currently on screen (or being presented), if any.
		/// </summary>
		public UIAlertController ActionSheet { get; private set; }
		Action actionSheetCancel;
		public UIPopoverController Popover { get; set; }

		/// <summary>
		/// The view controller at the top of the scene window's presentation stack.
		/// </summary>
		public UIViewController TopmostViewController {
			get {
				var vc = window?.RootViewController;
				while (vc?.PresentedViewController is UIViewController pvc && !pvc.IsBeingDismissed) {
					vc = pvc;
				}
				return vc;
			}
		}

		/// <summary>
		/// Shows an action sheet anchored to a bar button item (as a popover on iPad).
		/// The action with style Cancel is also run if the sheet is dismissed by
		/// DismissSheetsAndPopovers.
		/// </summary>
		public void ShowActionSheet (string title, UIBarButtonItem anchor, params (string Title, UIAlertActionStyle Style, Action Action)[] actions)
		{
			var presenter = TopmostViewController;
			if (presenter == null) {
				Log.Error ("No view controller to present the action sheet from");
				return;
			}

			var sheet = UIAlertController.Create (string.IsNullOrEmpty (title) ? null : title, null, UIAlertControllerStyle.ActionSheet);

			void Finish (Action action)
			{
				if (ActionSheet == sheet) {
					ActionSheet = null;
					actionSheetCancel = null;
				}
				if (action == null)
					return;
				// Run after the sheet is gone so the action can present its own UI
				NSOperationQueue.MainQueue.AddOperation (() => {
					try {
						action ();
					}
					catch (Exception ex) {
						Log.Error (ex);
					}
				});
			}

			Action cancel = null;
			foreach (var a in actions) {
				var action = a.Action;
				if (a.Style == UIAlertActionStyle.Cancel)
					cancel = action;
				sheet.AddAction (UIAlertAction.Create (a.Title, a.Style, _ => Finish (action)));
			}

			if (sheet.PopoverPresentationController is UIPopoverPresentationController popover) {
				if (anchor != null) {
					popover.BarButtonItem = anchor;
				}
				else {
					var view = presenter.View;
					popover.SourceView = view;
					popover.SourceRect = new CGRect (view.Bounds.GetMidX (), view.Bounds.GetMidY (), 0, 0);
					popover.PermittedArrowDirections = 0;
				}
			}

			ActionSheet = sheet;
			actionSheetCancel = () => Finish (cancel);
			presenter.PresentViewController (sheet, true, null);
		}

		public bool DismissSheetsAndPopovers (bool animated = true)
		{
			var r = false;
			if (ActionSheet is UIAlertController sheet) {
				var cancel = actionSheetCancel;
				ActionSheet = null;
				actionSheetCancel = null;
				if (sheet.PresentingViewController != null && !sheet.IsBeingDismissed) {
					sheet.DismissViewController (animated, null);
					r = true;
				}
				cancel?.Invoke ();
			}
			if (Popover != null && Popover.PopoverVisible) {
				Popover.Dismiss (animated);
				r = true;
			}
			return r;
		}

		public static CultureInfo CurrentCulture = CultureInfo.InvariantCulture;

		static void UpdateCurrentCulture ()
		{
			var cult = GetCultureInfoFromCurrentNSLocale ();
			Log.Info ("Culture set to: " + cult);
			CurrentCulture = cult;
		}

		public static CultureInfo GetCultureInfoFromCurrentNSLocale ()
		{
			CultureInfo cult = null;

			var current = NSLocale.CurrentLocale;
			var localeId = current.LocaleIdentifier;
			var regionId = "";
			var languageId = localeId;

			var u = localeId.IndexOf ('_');
			if (u > 0) {
				regionId = localeId.Substring (u + 1);
				languageId = localeId.Substring (0, u);
			}

			Log.Info ($"Locale: {languageId} in {regionId}");

			try {
				cult = CultureInfo.GetCultureInfo (languageId + "-" + regionId);
			}
			catch (Exception) {
				cult = null;
			}

			if (cult == null) {
				try {
					cult = CultureInfo.GetCultureInfo (languageId);
				}
				catch (Exception) {
					cult = null;
				}
			}

			if (cult == null) {
				Log.Error ("Failed to recognize locale: " + localeId);
				return CultureInfo.InvariantCulture;
			}
			else {
				return cult;
			}
		}

#region Quick UI stuff

		public static void Alert (string title, Exception ex)
		{
			Console.WriteLine (ex);
			ShowAppAlert (title, ex.Message);
		}

		/// <summary>
		/// Wraps an async UI action so that exceptions are logged and shown
		/// to the user instead of crashing the app (FormAction takes an Action,
		/// so async lambdas passed to it are async void).
		/// </summary>
		Action SafeAsyncAction (string name, Func<Task> action)
		{
			return async () => {
				try {
					await action ();
				}
				catch (Exception ex) {
					Log.Error (name, ex);
					ShowAlert (name + " Failed", ex.Message);
				}
			};
		}

		/// <summary>
		/// Shows an alert with an OK button from the topmost view controller.
		/// <paramref name="onOk"/> runs when the user taps OK.
		/// </summary>
		public void ShowAlert (string title, string message, Action onOk = null)
		{
			ShowChoiceAlert (title, message, ("OK", UIAlertActionStyle.Default, onOk));
		}

		/// <summary>
		/// Shows an alert with the given buttons from the topmost view controller.
		/// UIAlertView doesn't present under the UIScene lifecycle, so use this instead.
		/// </summary>
		public void ShowChoiceAlert (string title, string message, params (string Title, UIAlertActionStyle Style, Action Action)[] buttons)
		{
			var presenter = TopmostViewController;
			if (presenter == null) {
				Log.Error ($"No view controller to present alert from: {title}: {message}");
				return;
			}
			var alert = UIAlertController.Create (string.IsNullOrEmpty (title) ? null : title, message, UIAlertControllerStyle.Alert);
			foreach (var b in buttons) {
				var action = b.Action;
				alert.AddAction (UIAlertAction.Create (b.Title, b.Style, _ => {
					try {
						action?.Invoke ();
					}
					catch (Exception ex) {
						Log.Error (ex);
					}
				}));
			}
			presenter.PresentViewController (alert, true, null);
		}

		/// <summary>
		/// Shows an alert from anywhere in the app (no-op logging if the app delegate isn't ready).
		/// </summary>
		public static void ShowAppAlert (string title, string message, Action onOk = null)
		{
			if (Shared is { } d)
				d.ShowAlert (title, message, onOk);
			else
				Log.Error ($"{title}: {message}");
		}

#endregion

#region Thumbnails

		public ImageCache ThumbnailCache { get; private set; }

		public virtual string GetThumbnailKey (IFile file, Theme theme)
		{
			if (file == null)
				return "";

			return string.Format ("{0}-{1}{2}",
				FileSystemManager.Shared.ActiveFileSystem.Id,
				file.Path.Replace ('/', '-').Replace ('.', '-'),
				theme.IsDark ? "-Dark15" : "-Light15");
		}

		readonly SemaphoreSlim thumbGate = new SemaphoreSlim (4);

		public virtual async Task<UIImage> GenerateThumbnailAsync (DocumentReference docRef, Praeclarum.Graphics.SizeF size, Theme theme, nfloat scale, CancellationToken cancellationToken)
		{
			UIImage r = null;

			IDocument doc = null;
			LocalFileAccess local = null;
			var opened = false;

			//
			// Draw the document
			//
			try {
				await thumbGate.WaitAsync ().ConfigureAwait (false);
				if (cancellationToken.IsCancellationRequested) {
					return null;
				}

				local = await docRef.File.BeginLocalAccess ().ConfigureAwait (false);
				var f = local.LocalPath;

				doc = App.CreateDocument (f);
				await doc.OpenAsync ().ConfigureAwait (false);
				opened = true;

				//				Console.WriteLine ("GenerateThumbnail: " + docRef.File.Path + " " + docRef.File.ModifiedTime);

				r = await GenerateDocumentThumbnailAsync (doc, size, theme, scale);

			}
			catch (Exception ex) {
				Console.WriteLine ("FAILED to genenerate thumbnail for {0}, {1}", docRef.File.Path, ex.Message);
				Console.WriteLine (ex);
			}
			finally {
				thumbGate.Release ();
			}

			if (opened) {
				try {
					await doc.CloseAsync ().ConfigureAwait (false);
					doc.Dispose ();
				}
				catch (Exception ex) {
					Console.WriteLine (ex);
				}
			}

			if (local != null) {
				try {
					await local.End ().ConfigureAwait (false);
				}
				catch (Exception ex) {
					Console.WriteLine (ex);
				}
			}

			return r;
		}

		async Task<UIImage> GenerateDocumentThumbnailAsync (IDocument s, Praeclarum.Graphics.SizeF size, Theme theme, nfloat scale)
		{
			return await Task.Run (() => {

				var width = (int)(size.Width * scale);
				var height = (int)(size.Height * scale);

				using (var colorSpace = CoreGraphics.CGColorSpace.CreateDeviceRGB ()) {
					using (var c = new CoreGraphics.CGBitmapContext (
									  IntPtr.Zero,
									  width,
									  height,
									  8,
									  4 * width,
									  colorSpace,
									  CoreGraphics.CGImageAlphaInfo.NoneSkipFirst)) {

						c.TranslateCTM (0, height);
						c.ScaleCTM (scale, -scale);

						var g = new Praeclarum.Graphics.CoreGraphicsGraphics (c, true);
						App.DrawThumbnail (s, g, size, theme, readOnlyDoc: false);

						//
						// Create the bitmap
						//
						return UIImage.FromImage (c.ToImage (), scale, UIImageOrientation.Up);
					}
				}
			});
		}

#endregion

#region Actions

		public async Task PerformActionOnDocument (DocumentReference docRef, UIViewController fromController, UIBarButtonItem fromButton)
		{
			try {

				if (docRef == null)
					return;

				var ad = this;

				if (ad.DismissSheetsAndPopovers ())
					return;

				NSObject[] items = new NSObject[0];
				UIActivity[] aa = new UIActivity[0];

				try {

					var d = (await docRef.Open ()) as TextDocument;

					if (d != null) {
						items = await d.GetActivityItemsAsync (fromController);
						aa = await d.GetActivitiesAsync (fromController);
					}

					await docRef.Close ();

				}
				catch (Exception ex) {
					Debug.WriteLine (ex);
				}

				if (items.Length > 0) {
					var tcs = new TaskCompletionSource<bool> ();
					var a = new UIActivityViewController (items, aa);
					a.ModalPresentationStyle = UIModalPresentationStyle.Popover;

					a.CompletionHandler = (x, success) => {
						Console.WriteLine ("COMPLETE {0} {1}", x, success);
						tcs.TrySetResult (success);
					};

					if (UIDevice.CurrentDevice.CheckSystemVersion (8, 0)) {
						if (a.PopoverPresentationController != null) {
							try {
								a.PopoverPresentationController.BarButtonItem = fromButton;
							}
							catch (Exception) {
								a.PopoverPresentationController.SourceView = fromController.View;
							}
						}
					}

					fromController.PresentViewController (a, true, null);

					await tcs.Task;
				}

			}
			catch (Exception ex) {
				Console.WriteLine ("Perform Act of Doc Failed: " + ex);
			}


		}

#endregion

#region MRU

		protected class MRU
		{
			List<Tuple<string, string>> entries = new List<Tuple<string, string>> ();

			public void InitializeMRU ()
			{
				entries =
					UIApplication.SharedApplication.ShortcutItems
						.Where (i => i.Type == "open" && i.UserInfo != null)
						.Select (scitem => {
							var path = scitem.UserInfo["path"].ToString ();
							var fsId = scitem.UserInfo["fsId"].ToString ();
							return Tuple.Create (fsId, path);
						}).ToList ();
			}

			public void AddToMRU (IFileSystem fs, DocumentReference docRef)
			{
				var key = Tuple.Create (fs.Id, docRef.File.Path);

				var i = entries.IndexOf (key);

				if (i == 0) {
					// OK
					return;
				}
				else if (i > 0) {
					entries.RemoveAt (i);
				}
				entries.Insert (0, key);

				Console.WriteLine ("SAVE MRU {0}: {1}", entries.Count, docRef);

				var icon = UIApplicationShortcutIcon.FromType (UIApplicationShortcutIconType.Compose);
				var newItems = entries.Take (3).Select (UIApplicationShortcutItem (e) => {
					var fsId = e.Item1;
					var path = e.Item2;
					var name = System.IO.Path.GetFileNameWithoutExtension (path);
					var userInfo = new NSDictionary<NSString, NSObject> (
						keys: new[] { new NSString ("fsId"), new NSString ("path") },
						values: new NSObject[] { new NSString (fsId), new NSString (path) });
					var item = new UIMutableApplicationShortcutItem ("open", "Open " + name, "", icon, userInfo);
					return item;
				}).ToArray ();
				UIApplication.SharedApplication.ShortcutItems = newItems;
			}
		}

#endregion

		public async Task ShowPatronAsync (UIViewController presenterController = null)
		{
			var pvc = presenterController ?? PresenterController;
			var pform = new PatronForm (GetPatronMonthlyPrices ());
			var nav = new UINavigationController (pform);
			nav.ModalPresentationStyle = UIModalPresentationStyle.FormSheet;
			await pvc.PresentViewControllerAsync (nav, true);
		}

		public void PromotePro (string failure, UIViewController presenterController = null)
		{
			BeginInvokeOnMainThread(() =>
			{
				var pvc = presenterController ?? PresenterController;
				var message = $"{App.ProSymbol} This feature is only available in {App.Name} Pro.\n\nYou can unlock this feature and others by clicking \"Learn More\" below.";

				var alert = UIAlertController.Create(failure, message, UIAlertControllerStyle.Alert);
				alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, (a) =>
				{
				}));
				alert.AddAction(UIAlertAction.Create("Learn More About Pro", UIAlertActionStyle.Default, (a) =>
				{
					ShowPro (pvc);
				}));
				pvc.PresentViewController(alert, true, null);
			});
		}

		public void ShowPro (UIViewController presenterController = null)
		{
			BeginInvokeOnMainThread(() =>
			{
				var pvc = presenterController ?? PresenterController;
				var pform = new ProForm ();
				var nav = new UINavigationController (pform);
				nav.ModalPresentationStyle = UIModalPresentationStyle.FormSheet;
				pvc.PresentViewController (nav, true, null);
			});
		}

		public virtual IEnumerable<Tuple<int, string>> GetPatronMonthlyPrices ()
		{
			return Enumerable.Empty<Tuple<int, string>> ();
		}

		public virtual IEnumerable<string> GetTipDollars ()
		{
			return Enumerable.Empty<string> ();
		}

		public virtual NSUrl GetFirstRunOpenUrl () => null;

		public void NagForReviewIfAppropriate (TimeSpan delay)
		{
			if (ReviewNagging is ReviewNagging n) {
				if (n.ShouldPresent) {
					Task.Delay (delay).ContinueWith (_ => {
						BeginInvokeOnMainThread (() => {
							n.PresentIfAppropriate ();
						});
					});
				}
			}
		}
	}

	public class DocumentsBrowserDelegate : UIDocumentBrowserViewControllerDelegate
	{
		readonly DocumentApplication app;
		UIDocument lastCreatedDoc = null;

		public DocumentsBrowserDelegate (DocumentApplication app)
		{
			this.app = app;
		}

		public NSUrl CreateTempUrl()
		{
			var docsDir = Path.GetTempPath ();
			string urlPath = Path.Combine (docsDir, app.DocumentBaseName + "." + app.DefaultExtension);
			try
			{
				if (File.Exists (urlPath))
					File.Delete (urlPath);
				File.WriteAllBytes(urlPath, Array.Empty<byte>());
			}
			catch
			{
			}
			var url = NSUrl.FromFilename (urlPath);
			return url;
		}

		public override void DidRequestDocumentCreation (UIDocumentBrowserViewController controller, System.Action<NSUrl, UIDocumentBrowserImportMode> importHandler)
		{
			try {
				var url = CreateTempUrl();
				var doc = (UIDocument)app.CreateDocument (url);
				lastCreatedDoc = doc; // Keep it alive for the GC
				doc.Save (url, UIDocumentSaveOperation.ForCreating, saveSuccess => {
					if (!saveSuccess) {
						importHandler (null, UIDocumentBrowserImportMode.None);
						return;
					}
					doc.Close (closeSuccess => {
						if (!closeSuccess) {
							importHandler (null, UIDocumentBrowserImportMode.None);
							return;
						}
						importHandler (url, UIDocumentBrowserImportMode.Move);
					});
				});
			}
			catch (Exception ex) {
				Log.Error (ex);
			}
		}

		/// <summary>
		/// Creates a new document in the app's Documents folder (where Gallery downloads go)
		/// and opens it. Used by New Circuit actions that don't go through the browser's create button.
		/// </summary>
		public async Task CreateAndPresentNewDocumentAsync (UIDocumentBrowserViewController controller)
		{
			var docsDir = Environment.GetFolderPath (Environment.SpecialFolder.MyDocuments);
			var ext = "." + app.DefaultExtension;
			var path = Path.Combine (docsDir, app.DocumentBaseName + ext);
			for (var i = 2; File.Exists (path); i++) {
				path = Path.Combine (docsDir, app.DocumentBaseName + " " + i + ext);
			}
			var url = NSUrl.FromFilename (path);
			var doc = (UIDocument)app.CreateDocument (url);
			if (!await doc.SaveAsync (url, UIDocumentSaveOperation.ForCreating)) {
				Log.Error ($"Failed to create new document: {url}");
				return;
			}
			await doc.CloseAsync ();
			PresentDocument (controller, url, true);
		}

		public override void DidPickDocumentUrls (UIDocumentBrowserViewController controller, NSUrl[] documentUrls)
		{
			var url = documentUrls.FirstOrDefault ();
			if (url != null) {
				Console.WriteLine ("PICK " + url);
				PresentDocument (controller, url, true);
			}
		}

		public override void DidImportDocument (UIDocumentBrowserViewController controller, NSUrl sourceUrl, NSUrl destinationUrl)
		{
			PresentDocument (controller, destinationUrl, true);
		}

		public override void FailedToImportDocument (UIDocumentBrowserViewController controller, NSUrl documentUrl, NSError error)
		{
			Console.WriteLine ("FAIL " + error);
		}

		Func<bool, Task> dismissLastDocument;
		IDocumentEditor presentedEditor;

		public void PresentDocument (UIDocumentBrowserViewController controller, NSUrl url, bool animated)
		{
			var editor = app.CreateDocumentEditor (url);
			if (editor is UIViewController vc) {
				var nvc = vc as UINavigationController;
				var theme = Theme.Current;
				if (nvc == null) {
					nvc = new UINavigationController (vc);
					theme.Apply (nvc);
				}
				var rvc = nvc.ViewControllers.FirstOrDefault ();
				nvc.ModalPresentationStyle = UIModalPresentationStyle.OverCurrentContext;
				nvc.ModalTransitionStyle = UIModalTransitionStyle.CrossDissolve;

				Func<bool, Task> dismiss = a => DismissEditor (editor, nvc, a);

				rvc.NavigationItem.LeftBarButtonItem = new UIBarButtonItem (UIBarButtonSystemItem.Done, (sender, e) => {
					dismiss (true);
					Interlocked.CompareExchange (ref dismissLastDocument, null, dismiss);
					Interlocked.CompareExchange (ref presentedEditor, null, editor);
				});

				var d = dismissLastDocument;
				if (d != null) {
					dismissLastDocument = null;
					d (animated).ContinueWith (x => BeginInvokeOnMainThread (Present));
				}
				else {
					Present ();
				}

				void Present ()
				{
					try {
						Log.Info ($"Loading editor: {editor}");

						editor.BindDocument ();
						controller.PresentViewController (nvc, animated, null);
						dismissLastDocument = dismiss;
						presentedEditor = editor;
						SaveLastUrl (url);
					}
					catch (Exception ex) {
						Log.Error (ex);
					}
				}
			}
		}

		async Task DismissEditor (IDocumentEditor editor, UINavigationController nvc, bool animated)
		{
			Log.Info ($"Closing editor: {editor}");

			ClearLastUrl ();

			var doc = editor.Document;
			var saveTask = editor.SaveDocument ();
			var dismissTask = nvc.DismissViewControllerAsync (animated);

			var rvc = nvc?.ViewControllers.FirstOrDefault ();
			var ni = rvc?.NavigationItem;
			if (ni != null)
				ni.LeftBarButtonItem = null;

			await saveTask;
			await dismissTask;

			editor.UnbindDocument ();
			editor.UnbindUI ();
			if (doc != null)
				await doc.CloseAsync ();
			//Console.WriteLine (doc);
		}

		/// <summary>
		/// Saves and closes the presented document without dismissing its UI or clearing the
		/// last URL. The scene is going away, and the document should reopen when it reconnects.
		/// </summary>
		internal async Task CloseDocumentForSceneDisconnectAsync ()
		{
			var editor = Interlocked.Exchange (ref presentedEditor, null);
			dismissLastDocument = null;
			if (editor == null)
				return;

			Log.Info ($"Closing editor for scene disconnect: {editor}");

			var doc = editor.Document;
			await editor.SaveDocument ();
			editor.UnbindDocument ();
			editor.UnbindUI ();
			if (doc != null)
				await doc.CloseAsync ();
		}

		static readonly NSString lastUrlKey = new NSString ("com.praeclarum.last-url");

		void SaveLastUrl (NSUrl url)
		{
			if (url == null)
				return;
			var data = url.CreateBookmarkData (NSUrlBookmarkCreationOptions.SecurityScopeAllowOnlyReadAccess, Array.Empty<string> (), null, out var error);
			if (error == null && data != null)
				NSUserDefaults.StandardUserDefaults.SetValueForKey (data, lastUrlKey);
		}

		void ClearLastUrl ()
		{
			NSUserDefaults.StandardUserDefaults.RemoveObject (lastUrlKey);
		}

		public void PresentLastDocument (UIDocumentBrowserViewController controller, bool animated)
		{
			NSUrl url = null;

			if (DocumentAppDelegate.Shared.Settings.IsFirstRun ()) {
				url = DocumentAppDelegate.Shared.GetFirstRunOpenUrl ();
			}

			if (url == null) {
				if (NSUserDefaults.StandardUserDefaults.ValueForKey (lastUrlKey) is NSData data) {
					var durl = NSUrl.FromBookmarkData (data, NSUrlBookmarkResolutionOptions.WithSecurityScope, null, out var isStale, out var error);
					if (error == null && !isStale) {
						url = durl;
					}
				}
			}

			if (url != null)
				PresentDocument (controller, url, animated);
		}
	}

	public class DocumentsNavigationController : UINavigationController
	{
		public DocumentsNavigationController (UIViewController root)
			: base (root)
		{
		}

		public override UIStatusBarStyle PreferredStatusBarStyle ()
		{
			try {
				var top = this.TopViewController as DocumentsViewController;
				return top != null ? top.PreferredStatusBarStyle () : DocumentAppDelegate.Shared.Theme.StatusBarStyle;
			}
			catch (Exception ex) {
				Log.Error (ex);
				return UIStatusBarStyle.Default;
			}
		}
	}
}

