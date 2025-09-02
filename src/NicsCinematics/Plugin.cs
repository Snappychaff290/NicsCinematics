using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.IO;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using Photon.Realtime;

namespace NicsCinematics;

[BepInAutoPlugin]
public partial class Plugin : BaseUnityPlugin
{
    internal static ManualLogSource Log { get; private set; } = null!;
    internal static Plugin Instance { get; private set; } = null!;

    // Configuration entries
    public static ConfigEntry<bool> EnableCinematics { get; private set; } = null!;
    public static ConfigEntry<float> SlowMotionScale { get; private set; } = null!;
    public static ConfigEntry<float> AudioDistance { get; private set; } = null!;

    private bool isSlowMotionActive = false;
    private GameObject? localPlayer = null;
    private Rigidbody? playerRigidbody = null;
    private PhotonView? playerPhotonView = null;
    private GameObject? audioSourceObject = null;
    private AudioSource? playerAudioSource = null;
    private AudioClip? loadedClip = null;
    private Coroutine? findPlayerCoroutine = null;
    
    // Store original time values
    private float originalTimeScale = 1f;
    private float originalFixedDeltaTime = 0.02f;

    private void Awake()
    {
        Instance = this;
        Log = Logger;

        SetupConfiguration();
        
        // Subscribe to scene changes
        SceneManager.sceneLoaded += OnSceneLoaded;
        
        // Preload audio once at startup
        StartCoroutine(PreloadAudio());
        
        Log.LogInfo($"Plugin {Name} is loaded!");
        Log.LogInfo("Controls:");
        Log.LogInfo("  Press '9' to toggle slow-motion for yourself (other players see you normally)");
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Stop any existing coroutine
        if (findPlayerCoroutine != null)
        {
            StopCoroutine(findPlayerCoroutine);
            findPlayerCoroutine = null;
        }
        
        // Clean up audio source object if it exists
        if (audioSourceObject != null)
        {
            Destroy(audioSourceObject);
            audioSourceObject = null;
        }
        
        // Reset player reference on scene change
        localPlayer = null;
        playerRigidbody = null;
        playerPhotonView = null;
        playerAudioSource = null;
        
        // Reset time scale if switching scenes while in slow-mo
        if (isSlowMotionActive)
        {
            Time.timeScale = originalTimeScale;
            Time.fixedDeltaTime = originalFixedDeltaTime;
            isSlowMotionActive = false;
        }
        
        Log.LogInfo($"Scene loaded: {scene.name}, resetting player references");
    }

    private void Update()
    {
        // Find local player if we haven't yet
        if (localPlayer == null && findPlayerCoroutine == null && PhotonNetwork.IsConnected && PhotonNetwork.LocalPlayer != null)
        {
            findPlayerCoroutine = StartCoroutine(DelayedFindLocalPlayer());
        }
        
        // Validate player still exists
        if (localPlayer != null && (localPlayer == null || !localPlayer.activeInHierarchy))
        {
            Log.LogInfo("Lost player reference, clearing...");
            localPlayer = null;
            playerRigidbody = null;
            playerPhotonView = null;
        }

        if (Input.GetKeyDown(KeyCode.Alpha9))
        {
            ToggleSlowMotion();
        }
        
        // Update audio source position to follow player
        if (audioSourceObject != null && localPlayer != null)
        {
            audioSourceObject.transform.position = localPlayer.transform.position;
        }
    }

    private void SetupConfiguration()
    {
        EnableCinematics = Config.Bind(
            "General",
            "EnableCinematics",
            true,
            "Enable cinematic effects and camera control"
        );

        SlowMotionScale = Config.Bind(
            "General",
            "SlowMotionScale",
            0.2f,
            new ConfigDescription(
                "Time scale when slow-motion is active (0.1 = 10% speed, 1.0 = normal speed)",
                new AcceptableValueRange<float>(0.1f, 1.0f)
            )
        );

        AudioDistance = Config.Bind(
            "Audio",
            "AudioDistance",
            50f,
            new ConfigDescription(
                "Maximum distance the slow-motion music can be heard from",
                new AcceptableValueRange<float>(5f, 100f)
            )
        );
    }

    private IEnumerator DelayedFindLocalPlayer()
    {
        // Wait a frame to ensure everything is initialized
        yield return new WaitForSeconds(0.5f);
        FindLocalPlayer();
        findPlayerCoroutine = null; // Clear reference when done
    }

    private void FindLocalPlayer()
    {
        if (localPlayer != null) return; // Already found
        
        try
        {
            // More specific search for the actual player character
            var photonViews = FindObjectsOfType<PhotonView>();
            
            foreach (var pv in photonViews)
            {
                // Skip if object is being destroyed or not mine
                if (pv == null || !pv.IsMine) continue;
                
                GameObject go = pv.gameObject;
                
                // Check for rigidbody on this object or parent
                Rigidbody rb = go.GetComponent<Rigidbody>();
                if (rb == null)
                {
                    rb = go.GetComponentInParent<Rigidbody>();
                }
                if (rb == null)
                {
                    rb = go.GetComponentInChildren<Rigidbody>();
                }
                
                if (rb != null)
                {
                    // Found a player-controlled object with physics
                    localPlayer = rb.gameObject; // Use the rigidbody's gameobject
                    playerPhotonView = pv;
                    playerRigidbody = rb;
                    
                    Log.LogInfo($"Found local player: {go.name} -> RB: {localPlayer.name} (PhotonView ID: {pv.ViewID})");
                    break;
                }
            }
            
            if (localPlayer == null)
            {
                Log.LogDebug("Local player not found in this search attempt");
            }
        }
        catch (System.Exception ex)
        {
            Log.LogError($"Error finding local player: {ex.Message}");
        }
    }

    private void ToggleSlowMotion()
    {
        if (!EnableCinematics.Value)
        {
            Log.LogInfo("Cinematics disabled in config");
            return;
        }

        if (localPlayer == null || playerRigidbody == null)
        {
            Log.LogWarning("Local player not found yet");
            return;
        }

        isSlowMotionActive = !isSlowMotionActive;

        if (isSlowMotionActive)
        {
            // Save original time scale
            originalTimeScale = Time.timeScale;
            originalFixedDeltaTime = Time.fixedDeltaTime;
            
            // Apply slow motion using Time.timeScale
            // This affects YOUR view of the game, making everything appear slow
            // But your actual position updates are still sent at normal rate to other players
            Time.timeScale = SlowMotionScale.Value;
            Time.fixedDeltaTime = originalFixedDeltaTime * SlowMotionScale.Value;
            
            // Start playing MP3 from player position
            PlayMp3FromPlayer();
            
            // Send RPC to notify others you're in slow-mo (they can hear your music)
            if (playerPhotonView != null)
            {
                playerPhotonView.RPC("OnPlayerSlowMotion", RpcTarget.Others, PhotonNetwork.LocalPlayer.NickName, true);
            }
            
            Log.LogInfo($"Personal slow-motion activated (scale: {SlowMotionScale.Value})");
            Log.LogInfo("Note: You see slow-motion, but other players see you moving normally");
        }
        else
        {
            // Restore original time scale
            Time.timeScale = originalTimeScale;
            Time.fixedDeltaTime = originalFixedDeltaTime;
            
            // Stop MP3
            StopMp3();
            
            // Notify others
            if (playerPhotonView != null)
            {
                playerPhotonView.RPC("OnPlayerSlowMotion", RpcTarget.Others, PhotonNetwork.LocalPlayer.NickName, false);
            }
            
            Log.LogInfo("Personal slow-motion deactivated");
        }
    }

    private void PlayMp3FromPlayer()
    {
        if (localPlayer == null || loadedClip == null)
        {
            Log.LogError($"Cannot play MP3: player={localPlayer != null}, clip={loadedClip != null}");
            return;
        }

        // Create a separate GameObject for the audio source that follows the player
        if (audioSourceObject == null)
        {
            audioSourceObject = new GameObject("SlowMotionAudioSource");
            DontDestroyOnLoad(audioSourceObject);
            playerAudioSource = audioSourceObject.AddComponent<AudioSource>();
            
            // Configure for 3D spatial audio
            playerAudioSource.spatialBlend = 1f; // Full 3D
            playerAudioSource.minDistance = 5f;
            playerAudioSource.maxDistance = AudioDistance.Value;
            playerAudioSource.rolloffMode = AudioRolloffMode.Linear;
            playerAudioSource.playOnAwake = false;
            playerAudioSource.loop = true;
            playerAudioSource.priority = 128;
            playerAudioSource.dopplerLevel = 0.5f;
        }
        
        // Position at player
        audioSourceObject.transform.position = localPlayer.transform.position;

        playerAudioSource!.clip = loadedClip;
        playerAudioSource.volume = 0.7f;
        playerAudioSource.pitch = 1f; // Keep pitch normal even in slow-mo
        playerAudioSource.Play();
        
        Log.LogInfo("Playing MP3 from player position (3D audio)");
    }

    private void StopMp3()
    {
        if (playerAudioSource != null && playerAudioSource.isPlaying)
        {
            playerAudioSource.Stop();
            playerAudioSource.clip = null;
            Log.LogInfo("Stopped MP3 playback");
        }
    }

    private IEnumerator PreloadAudio()
    {
        // Extract embedded MP3 to temp file
        string tempPath = Path.Combine(Path.GetTempPath(), "nics_cinematics_audio.mp3");
        bool extractionSuccessful = false;
        
        try
        {
            // Get embedded resource
            var assembly = Assembly.GetExecutingAssembly();
            var resourceName = "NicsCinematics.audio.mp3";
            
            using (Stream? stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    Log.LogError($"Could not find embedded resource: {resourceName}");
                    Log.LogError($"Available resources: {string.Join(", ", assembly.GetManifestResourceNames())}");
                }
                else
                {
                    // Write to temp file
                    using (FileStream fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                    {
                        stream.CopyTo(fileStream);
                        extractionSuccessful = true;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            Log.LogError($"Error loading embedded audio: {ex.Message}");
        }
        
        if (!extractionSuccessful)
        {
            yield break;
        }
        
        // Load audio from temp file
        using (var www = UnityEngine.Networking.UnityWebRequestMultimedia.GetAudioClip("file:///" + tempPath, AudioType.MPEG))
        {
            yield return www.SendWebRequest();

            if (www.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
            {
                loadedClip = UnityEngine.Networking.DownloadHandlerAudioClip.GetContent(www);
                Log.LogInfo("MP3 preloaded successfully");
            }
            else
            {
                Log.LogError($"Failed to load audio file: {www.error}");
            }
        }
    }
    
    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        
        // Restore time scale when plugin is destroyed
        if (isSlowMotionActive)
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
        }
        
        // Stop any running coroutines
        if (findPlayerCoroutine != null)
        {
            StopCoroutine(findPlayerCoroutine);
        }
        
        // Clean up audio source object
        if (audioSourceObject != null)
        {
            Destroy(audioSourceObject);
        }
        
        // Stop any playing audio
        if (isSlowMotionActive)
        {
            StopMp3();
        }
    }
}

// RPC extension for notifying other players
public static class PlayerSlowMotionRPC
{
    [PunRPC]
    public static void OnPlayerSlowMotion(string playerName, bool isActive)
    {
        // This is called on other clients when someone activates slow-mo
        if (isActive)
        {
            Plugin.Log.LogInfo($"Player {playerName} activated slow-motion (you see them normally)");
        }
        else
        {
            Plugin.Log.LogInfo($"Player {playerName} deactivated slow-motion");
        }
    }
}