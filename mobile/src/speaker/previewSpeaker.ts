import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import { isRunningInExpoGo } from 'expo';
import { createAudioPlayer, setAudioModeAsync, type AudioPlayer, type AudioStatus } from 'expo-audio';
import { activateKeepAwakeAsync, deactivateKeepAwake } from 'expo-keep-awake';
import { Platform } from 'react-native';
import { create } from 'zustand';

import { api } from '@/api/endpoints';
import type { Guid, SpeakerCommand, SpeakerStateReport } from '@/api/types';
import { API_BASE, apiUrl } from '@/lib/config';

// Expo Go on Android has no expo-audio media playback service (builds get it from the config plugin): background
// playback and lock-screen controls would only log "service binding failed" on every clip. The speaker asks
// people to keep Quefy open anyway. isRunningInExpoGo, not Constants.executionEnvironment: Expo Go 58 on Android
// reports "bare" there.
const playbackService = !(Platform.OS === 'android' && isRunningInExpoGo());

const KEEP_AWAKE_TAG = 'quefy-speaker';
const PREVIEW_MS = 30_000;

type SpeakerStatus = 'idle' | 'starting' | 'connected' | 'reconnecting' | 'error';

interface SpeakerUiState {
  roomId: Guid | null;
  speakerId: Guid | null;
  status: SpeakerStatus;
  itemId: Guid | null;
  playing: boolean;
  error: string | null;
}

/** Observable state of this device's preview speaker (for the Speaker sheet and mini player). */
export const useSpeakerState = create<SpeakerUiState>(() => ({
  roomId: null,
  speakerId: null,
  status: 'idle',
  itemId: null,
  playing: false,
  error: null,
}));

let connection: HubConnection | null = null;
let player: AudioPlayer | null = null;
let current: SpeakerCommand | null = null;
let reportTimer: ReturnType<typeof setInterval> | null = null;
let endedFor: Guid | null = null;
let statusSub: { remove: () => void } | null = null;
let watchdog: ReturnType<typeof setTimeout> | null = null;
let loadAttempts = 0;
let wantPlaying = false;

// A clip that is "playing" for this long without the clock moving is stuck (expired signed URL, stalled
// load, deactivated audio session): the server would otherwise show a playing track that nobody hears.
const STUCK_AFTER_MS = 5000;
const MAX_LOAD_ATTEMPTS = 2;

const set = (patch: Partial<SpeakerUiState>) => useSpeakerState.setState(patch);

function report() {
  if (!connection || connection.state !== HubConnectionState.Connected) return;
  const st = player?.currentStatus;
  const payload: SpeakerStateReport = {
    uri: null,
    itemId: current?.itemId ?? null,
    positionMs: Math.round((st?.currentTime ?? 0) * 1000),
    durationMs: Math.round(st?.duration ? st.duration * 1000 : PREVIEW_MS),
    isPlaying: !!st?.playing,
    title: current?.title ?? null,
    artist: current?.artist ?? null,
    artworkUrl: current?.artworkUrl ?? null,
  };
  connection.invoke('ReportState', payload).catch(() => undefined);
}

function clearWatchdog() {
  if (watchdog) clearTimeout(watchdog);
  watchdog = null;
}

function failCurrent(code: string, message: string) {
  const itemId = current?.itemId;
  clearWatchdog();
  wantPlaying = false;
  if (itemId) connection?.invoke('ReportError', itemId, code, message).catch(() => undefined);
}

/** (Re)loads the current clip with a clean, audible player and arms the stuck-playback watchdog. */
async function startClip(cmd: SpeakerCommand, positionMs: number) {
  const p = ensurePlayer();
  // The session can be deactivated by a call, Siri or a route change; claim it again before every clip.
  await setAudioModeAsync({ playsInSilentMode: true, shouldPlayInBackground: playbackService, interruptionMode: 'doNotMix' }).catch(() => undefined);
  p.muted = false;
  p.volume = 1;
  p.replace({ uri: apiUrl(cmd.previewUrl!) });
  if (positionMs > 1000) await p.seekTo(positionMs / 1000).catch(() => undefined);
  wantPlaying = true;
  p.play();
  armWatchdog(cmd);
}

function armWatchdog(cmd: SpeakerCommand) {
  clearWatchdog();
  watchdog = setTimeout(() => {
    if (current !== cmd || !wantPlaying || !player) return;
    const st = player.currentStatus;
    const moving = st.isLoaded && st.currentTime > 0.3;
    if (moving && !st.error) return;
    if (loadAttempts < MAX_LOAD_ATTEMPTS) {
      loadAttempts++;
      if (__DEV__) console.warn('[speaker] clip stuck, reloading', st.error, st.playbackState, st.reasonForWaitingToPlay);
      startClip(cmd, 0).catch(() => failCurrent('playback_failed', 'Could not play'));
    } else {
      failCurrent('playback_failed', st.error ?? 'Preview never started');
    }
  }, STUCK_AFTER_MS);
}

function onStatus(st: AudioStatus) {
  if (st.error && current && wantPlaying) failCurrent('playback_failed', st.error);
  const wasPlaying = useSpeakerState.getState().playing;
  set({ playing: st.playing });
  // Lock-screen pause, a phone call or a route change flip `playing` without a command: tell the server.
  if (wasPlaying !== st.playing && current) report();
  if (st.didJustFinish && current?.itemId && endedFor !== current.itemId) {
    endedFor = current.itemId;
    connection?.invoke('ReportEnded', current.itemId).catch(() => undefined);
  }
}

function ensurePlayer(): AudioPlayer {
  if (!player) {
    player = createAudioPlayer(null, { updateInterval: 500 });
    statusSub = player.addListener('playbackStatusUpdate', onStatus);
  }
  return player;
}

async function handle(cmd: SpeakerCommand) {
  const p = ensurePlayer();
  switch (cmd.type) {
    case 'play': {
      if (!cmd.previewUrl) {
        wantPlaying = false;
        clearWatchdog();
        p.pause();
        current = null;
        set({ itemId: null, playing: false });
        connection?.invoke('ReportError', cmd.itemId, 'not_found', 'No preview for this track').catch(() => undefined);
        return;
      }
      current = cmd;
      endedFor = null;
      loadAttempts = 0;
      set({ itemId: cmd.itemId });
      await startClip(cmd, cmd.positionMs ?? 0);
      try {
        if (playbackService) p.setActiveForLockScreen(true, {
          title: cmd.title ?? undefined,
          artist: cmd.artist ?? undefined,
          artworkUrl: cmd.artworkUrl ?? undefined,
        });
      } catch {
        /* lock screen controls are optional */
      }
      break;
    }
    case 'pause':
      wantPlaying = false;
      clearWatchdog();
      p.pause();
      break;
    case 'resume':
      wantPlaying = true;
      p.play();
      if (current) armWatchdog(current);
      break;
    case 'stop':
      wantPlaying = false;
      clearWatchdog();
      p.pause();
      current = null;
      set({ itemId: null, playing: false });
      break;
    // Preview speakers get a `play` per track; queueNext / clearNext don't apply.
    default:
      return;
  }
  setTimeout(report, 300);
}

/** Make this phone/browser the room's speaker: pair, connect to /hubs/speaker, obey commands. */
export async function startPreviewSpeaker(roomId: Guid, deviceName: string) {
  const cur = useSpeakerState.getState();
  if (cur.roomId === roomId && connection && cur.status !== 'error') return;
  await stopPreviewSpeaker();
  set({ roomId, status: 'starting', error: null });

  try {
    await setAudioModeAsync({ playsInSilentMode: true, shouldPlayInBackground: playbackService, interruptionMode: 'doNotMix' }).catch(() => undefined);
    ensurePlayer();

    const pair = await api.thisDevice(roomId, deviceName);
    if (useSpeakerState.getState().roomId !== roomId) return; // stopped while pairing
    set({ speakerId: pair.speakerId });

    const conn = new HubConnectionBuilder()
      .withUrl(`${API_BASE}${pair.hubPath || '/hubs/speaker'}`, { accessTokenFactory: () => pair.accessToken })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (c) => Math.min(10_000, 500 * 2 ** c.previousRetryCount) })
      // Drops and retries surface through the connection state; SignalR's own console errors would
      // only raise Expo's error overlay on every network blip.
      .configureLogging(LogLevel.Critical)
      .build();
    connection = conn;

    conn.on('command', (cmd: SpeakerCommand) => {
      handle(cmd).catch(() => conn.invoke('ReportError', cmd.itemId ?? null, 'playback_failed', 'Could not play').catch(() => undefined));
    });
    conn.on('hello', () => report());
    // Another speaker took over (or the host disconnected this one).
    conn.on('revoked', () => {
      if (connection === conn) void stopPreviewSpeaker();
    });
    conn.onreconnecting(() => set({ status: 'reconnecting' }));
    conn.onreconnected(() => {
      set({ status: 'connected' });
      report();
    });
    conn.onclose(() => {
      if (connection !== conn) return;
      // Gave up reconnecting: stop making noise and holding the screen awake; the sheet offers a retry.
      wantPlaying = false;
      clearWatchdog();
      player?.pause();
      if (reportTimer) clearInterval(reportTimer);
      reportTimer = null;
      deactivateKeepAwake(KEEP_AWAKE_TAG).catch(() => undefined);
      set({ status: 'error', error: 'disconnected', playing: false });
    });

    await conn.start();
    if (connection !== conn) {
      conn.stop().catch(() => undefined);
      return;
    }
    set({ status: 'connected' });
    report();
    reportTimer = setInterval(() => {
      if (player?.playing) report();
    }, 3000);
    activateKeepAwakeAsync(KEEP_AWAKE_TAG).catch(() => undefined);
  } catch (e) {
    // Leave nothing half-started: otherwise the UI claims "playing here" and retries become no-ops.
    const message = (e as Error)?.message ?? 'error';
    await stopPreviewSpeaker();
    set({ status: 'error', error: message });
    throw e;
  }
}

export async function stopPreviewSpeaker() {
  const { roomId, speakerId } = useSpeakerState.getState();
  if (reportTimer) clearInterval(reportTimer);
  reportTimer = null;
  const conn = connection;
  connection = null;
  await conn?.stop().catch(() => undefined);
  clearWatchdog();
  wantPlaying = false;
  if (player) {
    player.pause();
    try {
      player.clearLockScreenControls();
    } catch {
      /* optional */
    }
  }
  current = null;
  deactivateKeepAwake(KEEP_AWAKE_TAG).catch(() => undefined);
  if (roomId && speakerId) api.unpairSpeaker(roomId, speakerId).catch(() => undefined);
  set({ roomId: null, speakerId: null, status: 'idle', itemId: null, playing: false, error: null });
}

/** Free the native player (app teardown). */
export function disposePreviewSpeaker() {
  statusSub?.remove();
  statusSub = null;
  player?.remove();
  player = null;
}
