using System;
using System.IO;
using System.Security.Cryptography;
using System.Linq;
using System.Collections;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Enemy;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.AI;

[HarmonyPatch, BepInPlugin("local.dropkick.probe","Dropkick Test Only","1.0.0")]
public class Probe : BaseUnityPlugin
{
    static bool press, sampling, running, aiming;
    static AimAssist.AimTarget aimAt;
    static int nativeCalls;
    // During the repeated input test only, count entry to the native
    // animation instead of locking the next frame out with a real kick.
    [HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.TryKick)), HarmonyPrefix]
    static bool CountGroundKick()
    {
        if (!sampling) return true;
        nativeCalls++;
        return false;
    }
    static string profile;
    static System.Threading.Timer watchdog;
    // Guards left alive between tests must not end the run.
    [HarmonyPatch(typeof(PlayerHealthManager),nameof(PlayerHealthManager.Damage)), HarmonyPrefix]
    static bool Invulnerable() => false;
    // The combat timer runs out when a suite scores few kills.
    [HarmonyPatch(typeof(LevelController),nameof(LevelController.FailLevel)), HarmonyPrefix]
    static bool NeverFail() => false;
    [HarmonyPatch(typeof(InputManager),"GetMoveInput"), HarmonyPrefix]
    static bool Walk(ref Vector2 __result)
    {
        if (!running) return true;
        __result=Vector2.up;
        return false;
    }
    [HarmonyPatch(typeof(AimAssist.PlayerAimAssistManager),"GetHighlightedTarget"), HarmonyPrefix]
    static bool Aim(ref AimAssist.AimTarget __result)
    {
        if (!aiming) return true;
        __result=aimAt;
        return false;
    }
    void Awake()
    {
        profile = Path.Combine(Paths.GameRootPath,"test-profile") + "/";
        Debug.Log($"Probe {profile} batch={Application.isBatchMode}");
        if (!Directory.Exists(profile) || !Environment.GetCommandLineArgs().Contains("-batchmode")) { enabled=false; return; }
        new Harmony("local.dropkick.probe").PatchAll(typeof(Probe).Assembly);
        Application.runInBackground = true;
        if (Environment.GetCommandLineArgs().Contains("-probe-normal")) AudioListener.volume=0;
        // The game destroys this component's object, so watch from a timer.
        watchdog=new System.Threading.Timer(_=>
        {
            File.WriteAllText(profile+"timeout.txt","TEST TIMEOUT FAIL");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        },null,90000,-1);
        Debug.Log("Probe started");
    }

    [HarmonyPatch(typeof(UIStartScreenRoot),"Start"), HarmonyPostfix]
    static void Boot()
    {
        Debug.Log("Probe booted"); foreach(var ui in FindObjectsOfType<CurvedUIInputModule>()) ui.enabled=false;
        GameManager.instance.StartCoroutine(Run());
    }

    [HarmonyPatch(typeof(SaveSystem),"GetSettingsFilePath"), HarmonyPrefix]
    static bool Settings(ref string __result) { __result=profile+"settings.cfg"; return false; }

    [HarmonyPatch(typeof(UIButtonPrompt),"RefreshIcon"), HarmonyPrefix]
    static bool SkipDevicePrompt() => false;

    [HarmonyPatch(typeof(CurvedUIInputModule),"Process"), HarmonyPrefix]
    static bool SkipMenuInput() => false;

    [HarmonyPatch(typeof(SaveSystem),"GetSaveStateFilePath"), HarmonyPrefix]
    static bool Profile(ref string __result) { __result=profile+"IAYBSave.sav"; return false; }

    [HarmonyPatch(typeof(InputCheck),"Pressed"), HarmonyPrefix]
    static bool Press(InputCheck __instance, ref bool __result)
    {
        var input=GameManager.instance.inputManager;
        if (!(press && __instance==input.kick) && !(running && __instance==input.sprint)) return true;
        __result=true;
        return false;
    }

    static IEnumerator Run()
    {
        while (!GameManager.instance) yield return null;
        yield return null;
        var dll=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="Dropkick");
        using (var sha=SHA256.Create())
            Debug.Log("TEST DLL SHA256 "+BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(dll.Location))).Replace("-",""));
        int hooks = new[] { AccessTools.Method(typeof(Sounds.SoundManager),"Update"),
            AccessTools.Method(typeof(AudioObject),"Play"), AccessTools.Method(typeof(HUDEnemyRadioCamera),"PlayAudio") }
            .Count(method=>Harmony.GetPatchInfo(method)?.Prefixes.Any(p=>p.owner=="local.iayb.dropkick")==true);
        bool normalAudio=Environment.GetCommandLineArgs().Contains("-probe-normal");
        Debug.Log($"TEST audio hooks {hooks} normal {normalAudio}");
        if (normalAudio || hooks != 3) { Application.Quit(normalAudio && hooks==0 ? 0 : 1); yield break; }
        Debug.Log("Loading arena");
        SceneManager.LoadScene(21);
        yield return null;
        while (!GameManager.instance.player || !FindObjectOfType<UILevelIntro>()) yield return null;
        yield return null;
        FindObjectOfType<UILevelIntro>().StartContinue();
        var g=GameManager.instance;
        while (g.levelController.GetLevelState()!=LevelController.LevelState.Active) yield return null;
        yield return new WaitForSecondsRealtime(.25f);
        var m=g.player.GetMovementScript();
        var spawn = m.transform.position;
        var cam=g.cameraManager.GetManagersCamera();
        var buffer = new RenderTexture(768,432,24);
        cam.targetTexture=buffer;
        var capture = new Texture2D(768,432,TextureFormat.RGB24,false);
        cam.Render();
        yield return null;
        var fpsArg=Environment.GetCommandLineArgs().FirstOrDefault(a=>a.StartsWith("-probe-fps="));
        int fps=int.Parse(fpsArg?.Split('=')[1] ?? "60");
        Time.captureFramerate=fps;
        Debug.Log($"TEST capture fps {fps}");
        Debug.Log($"CAM {cam.enabled} mask {cam.cullingMask} arm {g.cameraManager.GetArmCamera().cullingMask}");
        Debug.Log($"Camera {cam.fieldOfView} arms {g.cameraManager.GetArmCamera().fieldOfView}, player height {m.GetStandingHeight()} jump {AccessTools.Field(typeof(PlayerMovement),"jumpHeight").GetValue(m)} gravity {AccessTools.Field(typeof(PlayerMovement),"gravityWeight").GetValue(m)}");
        var enemies=g.AI.GetActiveEnemies();
        Debug.Log($"Active {enemies.Count}, player {m.transform.position}, kicks {m.CanKick()}");
        var target=enemies.OrderBy(e=>Vector3.Distance(e.transform.position,m.transform.position)).First();
        var dir=Vector3.right;
        var pos=target.transform.position-dir*4.5f+Vector3.up*.68f;
        Debug.Log($"Enemy {target.transform.position}, head {target.GetHeadAnchor().position}, start {pos}");
        g.player.GetLookScript().SetBaseRotation(new Vector3(12,Quaternion.LookRotation(dir).eulerAngles.y,0));
        m.Teleport(pos);
        m.Propel(Vector3.up*2.5f);
        yield return null;
        yield return null;
        Debug.Log($"TEST before grounded {m.GetController().isGrounded} canjump {m.CanJump()} state {m.GetMoveState()} kick {m.CanKick()} paused {g.levelController.IsLevelPaused()} blocked {g.player.GetImmobilizer().IsMovementImmobilized()} vel {m.GetVerticalMomentum()} hooks {Harmony.GetPatchInfo(AccessTools.Method(typeof(PlayerMovement),"KickCheck"))?.Prefixes.Count}");
        press=true;
        yield return null;
        press=false;
        float start=Time.unscaledTime;
        float simulatedStart=Time.time;
        float next=0;
        while (Time.unscaledTime-start<1.4f || Time.time-simulatedStart<1.1f)
        {
            if (fps==60 && next<1.4f && Time.unscaledTime-start>=next)
            {
                Debug.Log($"t={Time.unscaledTime-start:F3} scale={Time.timeScale:F2} pos={m.transform.position:F2} legs={m.GetComponentsInChildren<PlayerStompLeg>().Length} targetAlive={target && target.IsAlive()} kills={g.levelController.GetEnemiesKilledInLevel()}");
                cam.Render();
                var previous=RenderTexture.active;
                RenderTexture.active=buffer;
                capture.ReadPixels(new Rect(0,0,768,432),0,0);
                RenderTexture.active=previous;
                File.WriteAllBytes(profile+"shot"+Mathf.RoundToInt(next*1000)+".png", capture.EncodeToPNG());
                next+=.065f;
            }
            yield return null;
        }
        foreach (var s in FindObjectsOfType<AudioSource>().Where(s=>s.ignoreListenerVolume && !s.mute))
            Debug.Log($"BYPASS {s.name} clip {s.clip} vol {s.volume} play {s.isPlaying} parent {s.transform.parent} components {string.Join(",",s.GetComponents<Component>().Select(c=>c.GetType().Name))}");
        var unmuted = FindObjectsOfType<AudioSource>().Count(s => s.isPlaying && !s.mute && s.ignoreListenerVolume && s.volume > 0);
        Debug.Log($"TEST audio {AudioListener.volume}, unmuted bypass sources {unmuted}");
        bool ok = g.levelController.GetEnemiesKilledInLevel()==1 && !target && Time.timeScale==1f &&
            m.GetComponentsInChildren<PlayerStompLeg>().Length==0 && AudioListener.volume==0 && unmuted==0;
        if (fps==60)
        {
            yield return Popup("Dropkick Kill","hud.png",buffer,capture);
        }
        var timer=g.levelController.GetCombatTimer();
        var paid=timer.GetAppliedIncreases();
        bool reward=paid.Length==1 && paid[0].GetDescription()=="Dropkick Kill" && Mathf.Abs(paid[0].GetAmount()-.8f)<.001f &&
            paid[0].GetIcon() && paid[0].GetIcon().width==128 && Mathf.Abs(timer.GetTime(false)-timer.GetTime()-.8f)<.01f &&
            g.levelController.GetGameplayTracker().GetKills()[0].GetKillScoreInfo()==paid[0];
        Debug.Log($"TEST reward entries={string.Join(",",paid.Select(i=>i.GetDescription()+" "+i.GetAmount()))} regained={timer.GetTime(false)-timer.GetTime():F2} "+(reward ? "PASS" : "FAIL"));
        ok &= reward;
        Debug.Log("TEST impact and cleanup " + (ok ? "PASS" : "FAIL"));
        if (Environment.GetCommandLineArgs().Contains("-probe-impact"))
        {
            Application.Quit(ok ? 0 : 1);
            yield break;
        }
        m.Teleport(spawn);
        m.ResetUprightMovement();
        yield return new WaitForSeconds(.3f);
        for (int i=0; i<90 && (!m.GetController().isGrounded || !m.CanJump()); i++) yield return null;
        bool standing=m.GetController().isGrounded && m.CanJump();
        press=true;
        yield return null;
        press=false;
        var normal=m.GetComponentsInChildren<PlayerStompLeg>();
        // The game assigns its spawned leg before asking CanJump(), which
        // makes IsGroundedKick unreliable. Check footing and native ownership.
        bool ground=standing && m.IsKicking() && normal.Length==1 && normal[0].enabled;
        Debug.Log($"TEST standing {standing}, native kick {m.IsKicking()}, leg count {normal.Length}");
        Debug.Log("TEST ground kick " + (ground ? "PASS" : "FAIL"));
        yield return new WaitForSeconds(.65f);
        m.Teleport(spawn+Vector3.up*3f);
        m.Propel(Vector3.up*2f);
        yield return null;
        press=true;
        yield return null;
        press=false;
        bool miss=m.GetComponentsInChildren<PlayerStompLeg>().Length==2;
        yield return new WaitForSeconds(.75f);
        miss &= m.GetComponentsInChildren<PlayerStompLeg>().Length==0 && g.levelController.GetEnemiesKilledInLevel()==1 && Time.timeScale==1;
        Debug.Log("TEST miss and recovery " + (miss ? "PASS" : "FAIL"));
        ok &= ground && miss;
        bool ground2=Environment.GetCommandLineArgs().Contains("-probe-suite=ground");
        Debug.Log("TEST suite "+(ground2 ? "ground" : Environment.GetCommandLineArgs().Contains("-probe-suite=overhead") ? "overhead" : Environment.GetCommandLineArgs().Contains("-probe-suite=bowling") ? "bowling" : "dive"));
        var keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
        if (Environment.GetCommandLineArgs().Contains("-probe-suite=bowling"))
        {
            yield return Bowling(g,m,dll,spawn,keyboard,ok,buffer,capture);
            yield break;
        }
        float standard = 0, heavy = 0;
        // Overhead starts as horizontal gap and height above the guard's feet.
        var overhead=new[]{new Vector2(.55f,2.9f),new Vector2(.9f,3.5f),new Vector2(.15f,2.6f)};
        // 9 dives at 50 degrees onto a guard below. 10 aims the same way past a
        // guard whose feet are 1.2 m above the player's, who must be left alone.
        // The overhead suite repeats 4 to 6, because guards duck at random.
        bool repeat=Environment.GetCommandLineArgs().Contains("-probe-suite=overhead");
        for (int round=ground2 ? 11 : 0; round<(repeat ? 15 : 11); round++)
        {
            int pass=repeat ? 4+round%3 : round;
            m.Teleport(spawn);
            m.ResetUprightMovement();
            yield return new WaitForSeconds(.35f);
            for (int i=0; i<90 && !m.GetController().isGrounded; i++) yield return null;
            if (pass==1 || pass==3 || pass==7 || pass==8)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F8));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
            }
            bool angled=pass>=9; // Own lane, clear of bodies left by earlier passes.
            // Move existing NPCs into clear air above the level, away from tents and trees.
            var lane=spawn+Vector3.up*20f+Vector3.forward*(angled ? 12f : 0f);
            int count=pass==2 ? 3 : pass==3 ? 0 : pass==7 ? 5 : pass==8 ? 2 : 1;
            var actors=enemies.Where(e=>e && e.IsAlive() && !e.IsKnockedDown()).Take(count).ToArray();
            for(int i=0; i<count; i++)
            {
                actors[i].GetComponent<NavMeshAgent>().updatePosition=false;
                actors[i].transform.position=lane+dir*(i*2.35f);
            }
            Transform bone=count>0 ? (Transform)AccessTools.Field(typeof(EnemyHuman),"waistBone").GetValue(actors[0]) : null;
            GameObject wall=null;
            if(pass==3)
            {
                wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.position=lane-dir*2.6f;
                wall.transform.localScale=new Vector3(.3f,8,8);
            }
            // Overhead passes also cover half a second and the game's own reward.
            float bonus=pass==5 ? .5f : pass==6 ? 0 : .8f;
            var plugin=AccessTools.Field(dll.GetType("YourKick.Dropkick"),"mod").GetValue(null);
            ((BepInEx.Configuration.ConfigEntry<float>)AccessTools.Field(plugin.GetType(),"bonus").GetValue(plugin)).Value=bonus;
            float before=timer.GetTime(false)-timer.GetTime();
            int listed=timer.GetAppliedIncreases().Length;
            int initial=g.levelController.GetEnemiesKilledInLevel();
            bool steep=pass>=4 && pass<=6;
            var from=steep ? overhead[pass-4] : default;
            g.player.GetLookScript().SetBaseRotation(new Vector3(steep ? 75 : angled ? 50 : 12,90,0));
            m.Teleport(steep ? lane-dir*from.x+Vector3.up*from.y :
                pass==9 ? lane-dir*2f+Vector3.up*2.2f : pass==10 ? lane-dir*1.1f-Vector3.up*1.2f : lane-dir*4.5f+Vector3.up*.68f);
            m.Propel(Vector3.zero);
            yield return null;
            yield return null;
            AccessTools.Field(typeof(PlayerMovement),"coyoteTimer").SetValue(m,.08f);
            bool ledge=!m.GetController().isGrounded && m.CanJump();
            press=true;
            yield return null;
            press=false;
            bool launched=m.GetComponentsInChildren<PlayerStompLeg>().Length==2;
            float limit=Time.time+.9f;
            float distance=0, height=0, maxSpeed=0;
            bool bounced=false, felled=false;
            while(Time.time<limit)
            {
                if (bone)
                {
                    distance=Mathf.Max(distance,Vector3.Dot(bone.position-lane,dir));
                    height=Mathf.Max(height,bone.position.y-lane.y);
                }
                var v=Vector3.Dot(m.GetFlatVelocity(),dir);
                maxSpeed=Mathf.Max(maxSpeed,v);
                if (v<-.3f) bounced=true;
                if (pass==8 && actors[1] && actors[1].IsKnockedDown()) felled=true;
                yield return null;
            }
            int kills=g.levelController.GetEnemiesKilledInLevel()-initial;
            if(pass==0) standard=distance;
            if(pass==1) heavy=distance;
            // Standard floors the second guard. Overkill stops at four of five.
            bool tally=pass==7 ? kills==4 && FindObjectsOfType(dll.GetType("YourKick.FollowThrough")).Length==4 : pass==8 ? kills==1 && felled : pass==10 ? kills==0 : kills==count;
            if(wall) Destroy(wall);
            var added=timer.GetAppliedIncreases().Skip(listed).ToArray();
            float gained=timer.GetTime(false)-timer.GetTime()-before;
            // One entry per kill: the kick itself, then a second for each bowled guard.
            bool payout=added.Length==kills && added.Count(i=>i.name=="Dropkick Kill")==(kills>0 && bonus>0 ? 1 : 0) &&
                added.Count(i=>i.name=="Bowling Kill")==Mathf.Max(0,kills-1) &&
                Mathf.Abs(gained-(kills==0 ? 0 : (bonus>0 ? bonus : .3f)+kills-1))<.02f;
            bool passed=ledge && launched && tally && payout && (pass==3 ? bounced : steep ? maxSpeed<8f && distance>8f : angled ? maxSpeed<13f && (pass==10 || distance>8f) : maxSpeed>15f);
            Debug.Log($"TEST pass={pass} ledge={ledge} launched={launched} speed={maxSpeed:F2} travel={distance:F2} height={height:F2} kills={kills}/{count} felled={felled} gained={gained:F1} [{string.Join(",",added.Select(i=>i.name))}] rebound={bounced} ok={passed}");
            ok &= passed;
        }
        if (!ground2)
        {
            ok &= repeat || standard>8 && heavy>standard*1.6f;
            Debug.Log($"TEST launch comparison {standard:F2}m -> {heavy:F2}m");
            if (ok) Debug.Log("End probe");
            Application.Quit(ok ? 0 : 1);
            yield break;
        }
        g.player.GetLookScript().SetBaseRotation(new Vector3(5,90,0));
        var platform=GameObject.CreatePrimitive(PrimitiveType.Cube);
        var deck=spawn+Vector3.up*11f;
        platform.transform.position=deck-Vector3.up*.5f;
        platform.transform.localScale=new Vector3(30,1,6);
        // 0 stands mid-platform, 1 stands with the centre past the edge,
        // the rest sprint downhill on the player's own movement code.
        float[] slopes={0,0,12,25,35};
        var supported=AccessTools.Method(dll.GetType("YourKick.Dropkick"),"Supported");
        var coyote=AccessTools.Field(typeof(PlayerMovement),"coyoteTimer");
        float coyoteLength=(float)AccessTools.Field(typeof(PlayerMovement),"coyoteTimeDuration").GetValue(m);
        for(int run=0; run<slopes.Length; run++)
        {
            platform.transform.rotation=Quaternion.Euler(0,0,-slopes[run]);
            Physics.SyncTransforms();
            float along=run==0 ? 0 : run==1 ? 15.2f : -12f;
            var lip=deck-Vector3.up*.5f+platform.transform.rotation*new Vector3(along,.5f,0);
            m.Teleport(lip+Vector3.up*.14f);
            m.ResetUprightMovement();
            m.Propel(Vector3.zero);
            running=run>1;
            yield return new WaitForSeconds(.6f);
            // Read the mod's own ground decision every frame. A real dive would
            // zero the coyote timer and spoil the samples after it.
            int gaps=0, footing=0, wrong=0;
            for(int i=0;i<36;i++)
            {
                if(!m.GetController().isGrounded) gaps++;
                bool standing2=m.CanJump();
                bool held=(bool)supported.Invoke(null,supported.GetParameters().Length==3 ? new object[]{g,m,m.GetVerticalMomentum()} :
                    new object[]{g,m,m.GetVerticalMomentum(),coyote.GetValue(m),coyoteLength});
                if(standing2) footing++;
                if(standing2 && !held) wrong++;
                yield return null;
            }
            // Then press Kick for real on the standing and shallow runs.
            nativeCalls=0;
            if(run<3)
            {
                sampling=press=true;
                for(int i=0;i<36;i++) yield return null;
                sampling=press=false;
            }
            running=false;
            Debug.Log($"TEST footing run={run} slope={slopes[run]} footing={footing}/36 wrong={wrong} contact gaps={gaps} native={nativeCalls} moved={m.transform.position.x-lip.x:F2}");
            ok &= wrong==0 && (run>2 || footing==36 && nativeCalls==36);
            m.EndSprint();
        }
        platform.transform.rotation=Quaternion.identity;
        Physics.SyncTransforms();
        m.Teleport(deck+Vector3.up*1.5f);
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        g.player.GetLookScript().SetBaseRotation(new Vector3(40,90,0));
        yield return null;
        yield return null;
        press=true;
        yield return null;
        press=false;
        bool airborne=m.GetComponentsInChildren<PlayerStompLeg>().Length==2;
        for(int i=0; i<fps && !m.GetController().isGrounded; i++) yield return null;
        bool landed=m.GetController().isGrounded;
        press=true;
        yield return null;
        press=false;
        Debug.Log($"TEST ground recovery airborne={airborne} landed={landed} native={m.IsKicking()}");
        ok &= airborne && landed && m.IsKicking();
        yield return new WaitForSeconds(.65f);
        m.Teleport(deck+Vector3.up*2f);
        yield return null;
        yield return null;
        m.Propel(Vector3.zero);
        yield return null;
        press=true;
        yield return null;
        press=false;
        // Queue a slide mid-dive and let the game start it on touchdown.
        float pre=m.GetFlatVelocity().magnitude;
        AccessTools.Field(typeof(PlayerMovement),"queueSkid").SetValue(m,true);
        float skid=0;
        for(int i=0; i<fps && skid==0; i++)
        {
            yield return null;
            pre=Mathf.Max(pre,m.GetMoveState()==PlayerMovement.MoveState.Upright ? m.GetFlatVelocity().magnitude : 0);
            if(m.GetMoveState()==PlayerMovement.MoveState.Skidding)
                skid=(float)AccessTools.Field(typeof(PlayerMovement),"skidVelocity").GetValue(m);
        }
        float cap=m.GetWalkSpeed()+m.GetAdditiveSprintSpeed()+(float)AccessTools.Field(typeof(PlayerMovement),"additiveSkidSpeed").GetValue(m);
        Debug.Log($"TEST landing skid pre={pre:F2} speed={skid:F2} cap={cap:F2}");
        ok &= pre>m.GetWalkSpeed()+m.GetAdditiveSprintSpeed() && skid>0 && skid<=cap+.01f;
        m.EndSkid();
        yield return new WaitForSeconds(.6f);
        m.Teleport(deck+Vector3.up*6f);
        m.ResetUprightMovement();
        m.Propel(Vector3.up*3f);
        yield return null;
        press=true;
        yield return null;
        press=false;
        bool firstDive=m.GetComponentsInChildren<PlayerStompLeg>().Count(l=>!l.enabled)==2;
        yield return new WaitForSeconds(.16f);
        // Transition through the game's real state setter without requiring a
        // particular level's perch prefab. The next jump must regain its kick.
        m.ChangeState(PlayerMovement.MoveState.Perching);
        m.Propel(Vector3.up*3f);
        yield return null;
        press=true;
        yield return null;
        press=false;
        bool restored=firstDive && m.GetComponentsInChildren<PlayerStompLeg>().Count(l=>!l.enabled)==2;
        Debug.Log($"TEST perch reset {restored} first={firstDive} state={m.GetMoveState()} scale={Time.timeScale}");
        ok &= restored;
        yield return new WaitForSeconds(.7f);
        m.Teleport(deck+Vector3.up*4f);
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        g.player.GetLookScript().SetBaseRotation(new Vector3(0,90,0));
        yield return null;
        yield return null;
        var prop=GameObject.CreatePrimitive(PrimitiveType.Cube);
        prop.SetActive(false);
        prop.layer=10;
        prop.GetComponent<Collider>().isTrigger=true;
        prop.AddComponent<Rigidbody>().isKinematic=true;
        prop.AddComponent<Enemy.DamageReceiver>();
        var relay=prop.AddComponent<TestRelay>();
        var button=prop.AddComponent<SwitchInteractable>();
        button.OverrideText("Test switch");
        AccessTools.Field(typeof(SwitchInteractable),"targets").SetValue(button,new MonoBehaviour[]{relay});
        prop.transform.position=m.transform.position+Vector3.up+dir*2;
        prop.SetActive(true);
        Physics.SyncTransforms();
        press=true;
        yield return null;
        press=false;
        bool native=m.IsKicking();
        yield return new WaitForSeconds(.15f);
        Debug.Log($"TEST switch native={native} toggled={relay.On} legs={m.GetComponentsInChildren<PlayerStompLeg>().Length} state={m.GetMoveState()}");
        ok &= native && relay.On;
        yield return new WaitForSeconds(1.1f);
        // Same live switch, but a guard 4.5 m ahead is under the reticle.
        var guard=enemies.First(e=>e && e.IsAlive() && !e.IsKnockedDown());
        guard.GetComponent<NavMeshAgent>().updatePosition=false;
        for (int trial=0; trial<5; trial++)
        {
            // One dive per jump: touch down before the next trial.
            m.Teleport(deck+Vector3.up*.14f);
            m.ResetUprightMovement();
            m.Propel(Vector3.zero);
            yield return new WaitForSeconds(.3f);
            m.Teleport(deck+Vector3.up*4f);
            // The old ground contact lasts one move and would refill the
            // coyote timer. Clear it once the controller has seen the air.
            yield return null;
            yield return null;
            m.ResetUprightMovement();
            m.Propel(Vector3.zero);
            yield return null;
            var kickPoint=m.transform.position+Vector3.up+dir*2;
            prop.transform.position=trial==0 ? kickPoint : spawn-Vector3.up*50f;
            if (guard) guard.transform.position=trial==0 ? m.transform.position+dir*4.5f : spawn+Vector3.up*40f;
            relay.Switch(false);
            aiming=true;
            aimAt=trial==0 ? guard.GetAimTarget() : null;
            EnvironmentalHazardExplosive lure=null;
            bool wasOn=false;
            if (trial==0) Debug.Log($"TEST priority guard={guard.name} target={(bool)aimAt} enemy={(aimAt ? aimAt.GetEnemy() : null)} at={guard.transform.position-m.transform.position:F2}");
            if (trial==1)
            {
                // A real barrel from the level beside the kick point.
                var barrel=FindObjectsOfType<EnvironmentalHazardExplosive>().First(e=>!e.dead);
                barrel.transform.position+=kickPoint+Vector3.forward*.95f-barrel.GetCenterPoint();
            }
            GameObject crate=null;
            if (trial==2)
            {
                // Falling past the top of a crate after a jump is still airborne.
                crate=GameObject.CreatePrimitive(PrimitiveType.Cube);
                crate.transform.position=m.transform.position-Vector3.up*.78f;
            }
            if (trial==4)
            {
                // A highlighted barrel over two metres from a live switch, both in reach.
                lure=FindObjectsOfType<EnvironmentalHazardExplosive>().First(e=>!e.dead && e.GetAimTarget());
                lure.transform.position+=kickPoint+Vector3.forward*1.7f-lure.GetCenterPoint();
                prop.transform.position=kickPoint-Vector3.forward*.7f;
                relay.gameObject.GetComponent<SwitchInteractable>().OnTimeUse=false;
                Physics.SyncTransforms();
                aimAt=lure.GetAimTarget();
                wasOn=relay.gameObject.GetComponent<SwitchInteractable>().GetIsOnState;
            }
            if (trial==3) relay.gameObject.GetComponent<SwitchInteractable>().OnTimeUse=true;
            if (trial==3) prop.transform.position=kickPoint;
            Physics.SyncTransforms();
            int near=Physics.OverlapSphere(kickPoint,.75f,Physics.AllLayers,QueryTriggerInteraction.Collide).Count(c=>c.GetComponent<Enemy.DamageReceiver>());
            float reach=aimAt ? Vector3.Distance(m.transform.position,aimAt.GetCenter()) : 0;
            press=true;
            yield return null;
            press=false;
            string status=$"reach={reach:F2} state={m.GetMoveState()} can={m.CanKick()} kicking={m.IsKicking()} grounded={m.GetController().isGrounded} v={m.GetVerticalMomentum():F1} fixed={g.player.GetImmobilizer().IsMovementImmobilized()}/{g.player.GetImmobilizer().InteractionsImmobilized()} dt={Time.deltaTime:F3} level={g.levelController.GetLevelState()} paused={g.levelController.IsLevelPaused()}";
            bool dive=m.GetComponentsInChildren<PlayerStompLeg>().Count(l=>!l.enabled)==2;
            if (trial==4)
            {
                bool kicked=m.IsKicking();
                yield return new WaitForSeconds(.15f);
                bool flipped=relay.gameObject.GetComponent<SwitchInteractable>().GetIsOnState!=wasOn;
                bool right=kicked && !dive && flipped && !lure.dead && reach<=m.GetKickDistance();
                Debug.Log($"TEST switch beside highlighted barrel native={kicked} toggled={flipped} barrel={lure.dead} {status} ok={right}");
                ok &= right;
                aiming=false;
                break;
            }
            string label=new[]{"guard over switch","barrel ignored","crate flyover","spent switch ignored"}[trial];
            Debug.Log($"TEST {label} dive={dive} nearby={near} toggled={relay.On} {(dive ? "" : status)}");
            ok &= dive && !relay.On && (trial==2 || near>0);
            aiming=false;
            if (crate) Destroy(crate);
            yield return new WaitForSeconds(.7f);
        }
        if (!ok) { Application.Quit(1); yield break; }
        Debug.Log("End probe");
        Application.Quit();
    }

    static IEnumerator Popup(string label, string file, RenderTexture buffer, Texture2D capture)
    {
        // Batch mode leaves the curved HUD undrawn. Copy the live popup onto
        // a flat canvas and give it a few frames to finish appearing.
        var popup=FindObjectsOfType<HUDTimerIncreaseListing>().FirstOrDefault(l=>l.GetComponentInChildren<TMPro.TMP_Text>().text.Contains(label));
        Debug.Log($"HUD popup={(popup ? popup.GetComponentInChildren<TMPro.TMP_Text>().text : "none")}");
        var lens=new GameObject("Popup lens").AddComponent<Camera>();
        lens.clearFlags=CameraClearFlags.SolidColor;
        lens.backgroundColor=new Color(.2f,.08f,.08f);
        lens.cullingMask=1<<5;
        lens.targetTexture=buffer;
        lens.enabled=false;
        var flat=new GameObject("Popup canvas") {layer=5}.AddComponent<Canvas>();
        flat.renderMode=RenderMode.ScreenSpaceCamera;
        flat.worldCamera=lens;
        flat.planeDistance=1;
        flat.scaleFactor=2;
        if (popup)
        {
            var copy=Instantiate(popup.gameObject,flat.transform);
            foreach (var part in copy.GetComponentsInChildren<MonoBehaviour>().Where(b=>b.GetType().Name.StartsWith("CurvedUI"))) DestroyImmediate(part);
            var rect=copy.GetComponent<RectTransform>();
            rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one*.5f;
            rect.anchoredPosition3D=Vector3.right*110;
            rect.localRotation=Quaternion.identity;
            rect.localScale=Vector3.one;
        }
        for (int i=0; i<40; i++) yield return null;
        Canvas.ForceUpdateCanvases();
        lens.Render();
        lens.targetTexture=null;
        var active=RenderTexture.active;
        RenderTexture.active=buffer;
        capture.ReadPixels(new Rect(0,0,768,432),0,0);
        RenderTexture.active=active;
        File.WriteAllBytes(profile+file,capture.EncodeToPNG());
        Destroy(flat.gameObject);
        Destroy(lens.gameObject);
    }

    static object Read(object owner, Type type, string field) => AccessTools.Field(type,field).GetValue(owner);

    // Rewards and contacts added in 1.3. Each case has a control where the
    // same setup must not score.
    static IEnumerator Bowling(GameManager g, PlayerMovement m, System.Reflection.Assembly dll, Vector3 spawn, Keyboard keyboard, bool ok, RenderTexture buffer, Texture2D capture)
    {
        var type=dll.GetType("YourKick.Dropkick");
        var mod=Read(null,type,"mod");
        var overkill=(BepInEx.Configuration.ConfigEntry<bool>)Read(mod,type,"overkill");
        var steer=(BepInEx.Configuration.ConfigEntry<bool>)Read(mod,type,"steer");
        var bowlingBonus=(BepInEx.Configuration.ConfigEntry<float>)Read(mod,type,"bowlingBonus");
        var bodies=AccessTools.Field(typeof(EnemyHumanRagdollManager),"rigidbodies");
        var timer=g.levelController.GetCombatTimer();
        var dir=Vector3.right;
        string[] names={"steer","steer off","high guard","high guard unaimed","downed","downed standard","plain bowling reward","falling body","barrel","slow body and barrel","barrel after a full chain","slow then fast over downed"};
        var bonus=(BepInEx.Configuration.ConfigEntry<float>)Read(mod,type,"bonus");
        var ledger=new System.Collections.Generic.List<(LevelCombatTimerIncreaseInformation info,float amount)>();
        for (int pass=0; pass<names.Length; pass++)
        {
            m.Teleport(spawn);
            m.ResetUprightMovement();
            yield return new WaitForSeconds(.35f);
            for (int i=0; i<90 && !m.GetController().isGrounded; i++) yield return null;
            // A lane each, clear of bodies left by earlier passes.
            var lane=spawn+Vector3.up*20f+Vector3.forward*(pass*6f-24f);
            overkill.Value=pass>=4 && pass!=5;
            steer.Value=pass!=1;
            bowlingBonus.Value=pass==6 ? 0 : pass==7 ? .7f : 1;
            bonus.Value=pass==7 ? .5f : .8f;
            int count=pass>=4 && pass<=7 || pass==11 ? 2 : 1;
            var guards=g.AI.GetActiveEnemies().Where(e=>e && e.IsAlive() && !e.IsKnockedDown()).Take(count).ToArray();
            foreach (var e in guards) e.GetComponent<NavMeshAgent>().updatePosition=false;
            guards[0].transform.position=lane+(pass<2 ? Vector3.forward*1.1f : pass<4 ? Vector3.up*1.75f : Vector3.zero);
            bool downed=pass==4 || pass==5 || pass==11;
            if (count==2)
            {
                guards[1].transform.position=lane+(pass==7 || pass==11 ? Vector3.down*50f : dir*2.35f+(downed ? Vector3.up*1.3f : Vector3.zero));
                if (downed) guards[1].KnockDown(dir,false);
            }
            EnvironmentalHazardExplosive barrel=null;
            if (pass>=8 && pass<=10)
            {
                barrel=FindObjectsOfType<EnvironmentalHazardExplosive>().First(e=>!e.dead);
                barrel.transform.position+=lane+dir*3.2f+Vector3.up*(pass!=9 ? 1.7f : 30f)-barrel.GetCenterPoint();
            }
            g.player.GetLookScript().SetBaseRotation(new Vector3(pass==2 || pass==3 ? -14 : 12,90,0));
            m.Teleport(lane-dir*4.5f+Vector3.up*(pass==2 || pass==3 ? 0 : .68f));
            m.Propel(Vector3.zero);
            yield return null;
            yield return null;
            // The last ground contact refills the coyote timer for one move.
            m.ResetUprightMovement();
            m.Propel(Vector3.zero);
            yield return null;
            // Turning and ducking swing the head sideways. Hold its offset from the dive.
            float side=m.transform.position.z+1.25f;
            void Hold() { if (pass<2 && guards[0] && guards[0].IsAlive()) guards[0].transform.position+=Vector3.forward*(side-guards[0].GetHeadAnchor().position.z); }
            Hold();
            Physics.SyncTransforms();
            aiming=true;
            aimAt=pass==3 ? null : guards[0].GetAimTarget();
            int initial=g.levelController.GetEnemiesKilledInLevel(), listed=timer.GetAppliedIncreases().Length;
            float before=timer.GetTime(false)-timer.GetTime();
            var wasDown=downed && guards[1].IsKnockedDown();
            var body=(Rigidbody[])bodies.GetValue(guards[0].GetRagdollManager());
            var waist=(Transform)AccessTools.Field(typeof(EnemyHuman),"waistBone").GetValue(guards[0]);
            press=true;
            yield return null;
            press=aiming=false;
            bool launched=m.GetComponentsInChildren<PlayerStompLeg>().Length==2;
            bool redirected=false, touched=false, boosted=false;
            float boost=0;
            float limit=Time.time+1f;
            while (Time.time<limit)
            {
                Hold();
                if (pass==7 && !redirected && guards[0]==null)
                {
                    // Drop the body straight onto a guard far from any wall.
                    redirected=true;
                    foreach (var b in body) if (b) b.velocity=Vector3.down*20f;
                    guards[1].transform.position=waist.position+Vector3.down*6f+dir*.3f;
                }
                if (pass==10 && !redirected && guards[0]==null)
                {
                    // Spend the four-guard budget. The body must still set off the barrel.
                    var follow=body.Select(b=>b ? b.GetComponentInParent(dll.GetType("YourKick.FollowThrough")) : null).FirstOrDefault(c=>c);
                    var victims=(System.Collections.Generic.HashSet<EnemyHuman>)Read(follow,follow.GetType(),"victims");
                    foreach (var e in g.AI.GetActiveEnemies().Where(e=>e).Take(3)) victims.Add(e);
                    redirected=victims.Count==4 && !barrel.dead;
                }
                if (pass==11 && guards[0]==null && !boosted)
                {
                    // Brush a downed guard at 8 m/s, then hit the same one fast.
                    // Speed is measured per physics step, so slow down first and
                    // bring the guard in once a slow step has been recorded.
                    if (!redirected) boost=Time.time+.16f;
                    boosted=redirected && Time.time>=boost;
                    if (!redirected || boosted)
                        foreach (var b in body) if (b) { b.velocity=dir*(boosted ? 25f : 8f); b.angularVelocity=Vector3.zero; }
                    redirected=true;
                    if (guards[1] && (boosted || Time.time>=boost-.1f))
                    {
                        guards[1].transform.position=waist.position+dir*(boosted ? 1.5f : .4f)+Vector3.down*.3f;
                        touched|=!boosted && guards[1].IsAlive() && guards[1].IsKnockedDown();
                    }
                }
                if (pass==9 && redirected)
                    touched|=Physics.OverlapSphere(waist.position,.7f,Physics.AllLayers,QueryTriggerInteraction.Collide).Any(c=>c.GetComponent<Enemy.DamageReceiver>()?.GetEnemy()==barrel);
                if (pass==9 && !redirected && guards[0]==null)
                {
                    // Touching a barrel at walking pace must not set it off.
                    redirected=true;
                    foreach (var b in body) if (b) b.velocity=dir*2f;
                    barrel.transform.position+=waist.position+dir*.4f-barrel.GetCenterPoint();
                    limit=Time.time+.12f;
                }
                yield return null;
            }
            int kills=g.levelController.GetEnemiesKilledInLevel()-initial;
            var added=timer.GetAppliedIncreases().Skip(listed).ToArray();
            float gained=timer.GetTime(false)-timer.GetTime()-before;
            int expected=pass==1 || pass==3 ? 0 : pass==5 || pass>=8 && pass<=10 ? 1 : count;
            float seconds=expected==0 ? 0 : expected==1 ? .8f : pass==6 ? 1.1f : pass==7 ? 1.2f : 1.8f;
            bool passed=launched && kills==expected && Mathf.Abs(gained-seconds)<.02f && (!downed || wasDown) &&
                (pass!=7 && pass<9 || redirected) && (pass!=9 && pass!=11 || touched) && (pass!=11 || boosted) &&
                (pass<8 || pass==11 || barrel && barrel.dead==(pass!=9)) &&
                added.Count(i=>i.name=="Bowling Kill")==(expected==2 && pass!=6 ? 1 : 0);
            Debug.Log($"TEST bowling '{names[pass]}' launched={launched} kills={kills}/{expected} gained={gained:F1}/{seconds:F1} [{string.Join(",",added.Select(i=>i.name))}] redirected={redirected} touched={touched} barrel={(barrel ? barrel.dead.ToString() : "-")} ok={passed}");
            ok &= passed;
            foreach (var i in added) ledger.Add((i,i.name=="Kill" ? .3f : i.name=="Bowling Kill" ? bowlingBonus.Value : bonus.Value));
            if (pass==4 && Time.captureFramerate==60) yield return Popup("Bowling Kill","hud-bowling.png",buffer,capture);
            yield return new WaitForSeconds(.2f);
            foreach (var e in guards) if (e && e.IsAlive()) e.transform.position=spawn+Vector3.up*60f+Vector3.forward*(80f+pass*4f);
        }
        // Two amounts were paid under each label. Every entry keeps its own,
        // in the timer and in the tracker behind the results screen.
        var tracked=g.levelController.GetGameplayTracker().GetKills().Select(k=>k.GetKillScoreInfo()).ToArray();
        bool history=ledger.All(l=>Mathf.Abs(l.info.GetAmount()-l.amount)<.001f) &&
            new[]{"Dropkick Kill","Bowling Kill"}.All(n=>ledger.Where(l=>l.info.name==n).Select(l=>l.amount).Distinct().Count()==2) &&
            ledger.GroupBy(l=>l.info).All(e=>tracked.Count(t=>t==e.Key)>=e.Count());
        Debug.Log($"TEST reward history kept={history} entries={ledger.Count}");
        ok &= history;

        // Land a miss, hop at once, and press Kick while the old dive recovers.
        var deck=GameObject.CreatePrimitive(PrimitiveType.Cube);
        deck.transform.position=spawn+Vector3.up*11f;
        deck.transform.localScale=new Vector3(40,1,8);
        // Touch down first, because the last case left its dive spent.
        m.Teleport(deck.transform.position+Vector3.up*.64f);
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        yield return new WaitForSeconds(.5f);
        m.Teleport(deck.transform.position+Vector3.up*2f);
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        g.player.GetLookScript().SetBaseRotation(new Vector3(60,90,0));
        yield return null;
        yield return null;
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        yield return null;
        press=true;
        yield return null;
        press=false;
        var first=Read(null,type,"flight");
        float left=Time.time;
        for (int i=0; i<60 && !m.GetController().isGrounded; i++) yield return null;
        yield return null;
        m.Propel(Vector3.up*5f);
        yield return null;
        yield return null;
        var old=Read(null,type,"flight");
        bool air=!m.GetController().isGrounded;
        press=true;
        yield return null;
        press=false;
        var second=Read(null,type,"flight");
        bool hop=first!=null && old==first && air && second!=null && second!=first && Time.time-left<.46f;
        Debug.Log($"TEST quick hop first={first!=null} recovering={old==first} air={air} dive={second!=null && second!=first} after={Time.time-left:F2} ok={hop}");
        ok &= hop;
        yield return new WaitForSeconds(.8f);

        // A late dive yields to a climb unless a guard is ahead or highlighted now.
        m.Teleport(deck.transform.position+Vector3.up*.64f);
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        yield return new WaitForSeconds(.5f);
        m.Teleport(spawn+Vector3.up*24f);
        g.player.GetLookScript().SetBaseRotation(new Vector3(0,90,0));
        yield return null;
        yield return null;
        m.ResetUprightMovement();
        m.Propel(Vector3.zero);
        yield return null;
        aiming=true;
        aimAt=null;
        press=true;
        yield return null;
        press=false;
        var committed=AccessTools.Method(type,"Committed");
        bool early=(bool)committed.Invoke(null,new object[]{m});
        yield return new WaitForSeconds(.22f);
        bool late=(bool)committed.Invoke(null,new object[]{m});
        var seen=g.AI.GetActiveEnemies().First(e=>e && e.IsAlive());
        seen.GetComponent<NavMeshAgent>().updatePosition=false;
        seen.transform.position=m.transform.position+dir*4f;
        Physics.SyncTransforms();
        aimAt=seen.GetAimTarget();
        bool found=(bool)committed.Invoke(null,new object[]{m});
        aiming=false;
        seen.transform.position=spawn+Vector3.up*60f;
        Debug.Log($"TEST commitment early={early} late={late} found={found} ok={early && !late && found}");
        ok &= early && !late && found;
        yield return new WaitForSeconds(.8f);

        // F8 only works while the level is running.
        bool mode=overkill.Value;
        var pausedField=AccessTools.Field(typeof(LevelController),"paused");
        for (int step=0; step<2; step++)
        {
            pausedField.SetValue(g.levelController,step==0);
            InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.F8));
            yield return null;
            InputSystem.QueueStateEvent(keyboard,new KeyboardState());
            yield return null;
            bool right=overkill.Value==(step==0 ? mode : !mode);
            Debug.Log($"TEST F8 paused={step==0} ok={right}");
            ok &= right;
        }
        if (ok) Debug.Log("End probe");
        Application.Quit(ok ? 0 : 1);
    }
}

public sealed class TestRelay : MonoBehaviour, ISwitchable
{
    public bool On {get; private set;}
    public void Switch(bool state) => On=state;
}


