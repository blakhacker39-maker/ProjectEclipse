using Eclipse.Content.TarAssets;
using Nekki.SF2.Core.Exceptions;
using Nekki.SF2.Core.Network;
using UnityEngine;
using UnityEngine.Video;
using UnityGui = UnityEngine.GUI;

namespace Nekki.SF2.GUI.Scenes
{
	public class GameLoaderScene : Scene<GameLoaderScene>
	{
		[SerializeField]
		private VideoClip introClip;

		[SerializeField]
		private GameObject logo;

		private LoadingModule FCFFELHCEEA = new LoadingModule();

		private bool CDCHAOBEMKH;

		private bool HOCNNFGOMHL;

		private bool EOKFGFADIIH;

		[SerializeField]
		private LockScreen _lockScreenPrefab;

		private static bool PIHEPFHMJHJ;
		private bool updateContent;
		private bool contentCheckStarted;

		public override ScreenType PNAJHDBDDLP
		{
			get
			{
				return get_SceneId();
			}
		}

		public VideoClip ENNDIAJLJOH
		{
			get
			{
				return get_IntroClip();
			}
		}

		public GameObject DODLJPFPIOB
		{
			get
			{
				return get_Logo();
			}
		}

		public override ScreenType get_SceneId()
		{
			return ScreenType.ModulePreloader;
		}

		public VideoClip get_IntroClip()
		{
			return introClip;
		}

		public GameObject get_Logo()
		{
			return logo;
		}

		protected override void Init(object data)
		{
			base.Init(data);
			updateContent = ContentUpdate.Enabled;
			Application.runInBackground = true;
			CDCHAOBEMKH = true;
			HOCNNFGOMHL = PIHEPFHMJHJ;
			EOKFGFADIIH = false;
			PIHEPFHMJHJ = true;
			get_Logo().SetActive(false);
			if (_lockScreenPrefab != null && LockScreen.get_Instance() == null)
			{
				Object.Instantiate(_lockScreenPrefab);
			}
		}

		private void Update()
		{
			if (updateContent && !ContentUpdate.Ready)
			{
				if (!contentCheckStarted)
				{
					contentCheckStarted = true;
					StartCoroutine(ContentUpdate.Prepare());
				}
				return;
			}

			if (EOKFGFADIIH)
			{
				Clear();
			}
			if (HOCNNFGOMHL)
			{
				Stop();
				HOCNNFGOMHL = false;
			}
			if (CDCHAOBEMKH)
			{
				Start();
				CDCHAOBEMKH = false;
			}
			if (!FCFFELHCEEA.JPDPHACFBFB())
			{
				FCFFELHCEEA.Start();
			}
			if (!FCFFELHCEEA.GCHANFIHDGH())
			{
				if (!GameUtils.LJOJHDOIFLN)
				{
					try
					{
						FCFFELHCEEA.JLPMOKPFECK();
					}
					catch (HackDetectedException ex)
					{
						GameUtils.LJOJHDOIFLN = true;
						ListSF.ELEBLBJKDBI().LCFENEAGDDG(ex.Message);
					}
				}
			}
			else if (FCFFELHCEEA.GCHANFIHDGH() && !FCFFELHCEEA.OOPMAAHJMCE())
			{
				EOKFGFADIIH = true;
			}
		}

		private void OnGUI()
		{
			if (!updateContent || ContentUpdate.Ready || !contentCheckStarted) return;
			var previousMatrix = UnityGui.matrix;
			float scale = Mathf.Max(1f, Mathf.Min(Screen.width / 640f, Screen.height / 360f));
			UnityGui.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
			float width = Mathf.Min(460f, Screen.width / scale - 32f);
			GUILayout.BeginArea(new Rect((Screen.width / scale - width) / 2f,
				Screen.height / scale / 2f - 55f, width, 110f), UnityGui.skin.box);
			GUILayout.Label(ContentUpdate.Status ?? "Checking for content updates...");
			if (!ContentUpdate.Checking && GUILayout.Button("Retry", GUILayout.Height(32f)))
				contentCheckStarted = false;
			GUILayout.EndArea();
			UnityGui.matrix = previousMatrix;
		}

		public void Restart()
		{
			HOCNNFGOMHL = true;
			CDCHAOBEMKH = true;
			SoundController.IsBackgroundMusicIntro = false;
			Sound.FAJONFGJBPD();
			Sound.GKMINHHAMAK();
		}

		public void Start()
		{
			Clear();
			FCFFELHCEEA.Stop();
			FCFFELHCEEA.AddModule(new PreInitializationModule());
			// Offline players need neither store licensing nor account/phone permissions.
			FCFFELHCEEA.AddModule(new AntichitingModule());
			FCFFELHCEEA.AddModule(new AttachFileModule());
			FCFFELHCEEA.AddModule(new InitializationModule());
			FCFFELHCEEA.AddModule(new IntroModule(this));
			FCFFELHCEEA.AddModule(new ParseModule());
			FCFFELHCEEA.AddModule(new LoginModule());
		}

		public static void Stop()
		{
			PIHEPFHMJHJ = false;
			GameUtils.OBJEKOBDMOE = false;
			GameUtils.GCDIGFODNFO = true;
			Module.Reset();
			ListSF.Reset();
			ServerProvider.Reset();
			AnimationData.BCILLFEBJHK();
			AiData.ClearAll();
		}

		private void Clear()
		{
			FCFFELHCEEA.ClearModules(true);
			EOKFGFADIIH = false;
		}
	}
}
