import { http } from './client';
import type {
  AuthResponse,
  CatalogTrackDto,
  CreateRoomRequest,
  DjIntent,
  DjSuggestResponse,
  Guid,
  JoinRoomResponse,
  MembersDto,
  MyRoomDto,
  PairingCodeDto,
  PairSpeakerResponse,
  PlaybackDto,
  QueueDto,
  QueueItemDto,
  RecapDto,
  RoomDto,
  RoomPreviewDto,
  RoomRole,
  RoomSettings,
  RoomSnapshotDto,
  SearchResponse,
  SkipStatusDto,
  SpeakerDto,
  SpeakerKind,
  UserDto,
  VibeMatchDto,
  VibePolicy,
  VibePresetDto,
  VibeStateDto,
} from './types';

export interface MetaDto {
  name: string;
  version: string;
  aiEnabled: boolean;
  publicBaseUrl: string;
  serverTime: string;
}

const room = (id: Guid) => `/rooms/${encodeURIComponent(id)}`;

/** Calls that may wait on the language model (backend budget: 45 s) or the music catalog. */
const AI_TIMEOUT = { timeoutMs: 60_000 };
const CATALOG_TIMEOUT = { timeoutMs: 20_000 };

/** Every REST operation of the Quefy API used by the app (docs/api-and-realtime.md §2). */
export const api = {
  // auth & me
  registerDevice: (body: { displayName: string; avatarColor?: string; locale?: string }) =>
    http.post<AuthResponse>('/auth/device', body, { auth: false }),
  logout: (refreshToken: string) => http.post<void>('/auth/logout', { refreshToken }, { auth: false }),
  me: () => http.get<UserDto>('/me'),
  updateMe: (body: { displayName?: string; avatarColor?: string; locale?: string }) => http.patch<UserDto>('/me', body),
  myRooms: () => http.get<MyRoomDto[]>('/me/rooms'),
  meta: () => http.get<MetaDto>('/meta', { auth: false }),

  // rooms
  createRoom: (body: CreateRoomRequest) => http.post<RoomDto>('/rooms', body, AI_TIMEOUT),
  previewRoom: (code: string) => http.get<RoomPreviewDto>(`/rooms/by-code/${encodeURIComponent(code)}`),
  joinRoom: (code: string) => http.post<JoinRoomResponse>(`/rooms/by-code/${encodeURIComponent(code)}/join`),
  snapshot: (roomId: Guid) => http.get<RoomSnapshotDto>(room(roomId)),
  updateRoom: (roomId: Guid, body: { name?: string; settings?: RoomSettings; expectedRevision: number }) =>
    http.patch<RoomDto>(room(roomId), body),
  leaveRoom: (roomId: Guid) => http.post<void>(`${room(roomId)}/leave`),
  endRoom: (roomId: Guid) => http.post<void>(`${room(roomId)}/end`),

  // members
  members: (roomId: Guid) => http.get<MembersDto>(`${room(roomId)}/members`),
  setRole: (roomId: Guid, userId: Guid, role: Exclude<RoomRole, 'host'>) =>
    http.patch<void>(`${room(roomId)}/members/${userId}`, { role }),
  removeMember: (roomId: Guid, userId: Guid, ban: boolean) =>
    http.delete<void>(`${room(roomId)}/members/${userId}`, { query: { ban: ban || undefined } }),

  // queue
  queue: (roomId: Guid) => http.get<QueueDto>(`${room(roomId)}/queue`),
  addTrack: (roomId: Guid, trackRef: string, idempotencyKey: string) =>
    http.post<QueueItemDto>(`${room(roomId)}/queue`, { trackRef }, { idempotencyKey, ...CATALOG_TIMEOUT }),
  removeItem: (roomId: Guid, itemId: Guid) => http.delete<void>(`${room(roomId)}/queue/${itemId}`),
  vote: (roomId: Guid, itemId: Guid, value: 1 | -1 | 0) =>
    http.put<QueueItemDto>(`${room(roomId)}/queue/${itemId}/vote`, { value }),
  approve: (roomId: Guid, itemId: Guid) => http.post<QueueItemDto>(`${room(roomId)}/queue/${itemId}/approve`),
  reject: (roomId: Guid, itemId: Guid) => http.post<QueueItemDto>(`${room(roomId)}/queue/${itemId}/reject`),
  pin: (roomId: Guid, itemId: Guid) => http.post<void>(`${room(roomId)}/queue/${itemId}/pin`),
  unpin: (roomId: Guid, itemId: Guid) => http.delete<void>(`${room(roomId)}/queue/${itemId}/pin`),
  history: (roomId: Guid, limit = 50) => http.get<QueueItemDto[]>(`${room(roomId)}/history`, { query: { limit } }),
  recap: (roomId: Guid) => http.get<RecapDto>(`${room(roomId)}/recap`),

  // playback
  playback: (roomId: Guid) => http.get<PlaybackDto>(`${room(roomId)}/playback`),
  skipVote: (roomId: Guid) => http.post<SkipStatusDto>(`${room(roomId)}/playback/skip-vote`),
  unskipVote: (roomId: Guid) => http.delete<void>(`${room(roomId)}/playback/skip-vote`),
  command: (roomId: Guid, command: 'play' | 'pause' | 'skip' | 'previous') => http.post<void>(`${room(roomId)}/playback/${command}`),

  // vibe & DJ
  vibePresets: () => http.get<VibePresetDto[]>('/vibes/presets'),
  vibe: (roomId: Guid) => http.get<VibeStateDto>(`${room(roomId)}/vibe`),
  setVibe: (roomId: Guid, body: { presetKey?: string | null; prompt?: string | null; policy?: VibePolicy }) =>
    http.put<VibeStateDto>(`${room(roomId)}/vibe`, body, AI_TIMEOUT),
  checkVibe: (roomId: Guid, trackRef: string) => http.post<VibeMatchDto>(`${room(roomId)}/vibe/check`, { trackRef }, AI_TIMEOUT),
  /** `intent` = a quick-chip key the server turns into a precise request; `prompt` = the guest's own words. */
  djSuggest: (roomId: Guid, ask: { prompt?: string; intent?: DjIntent }) =>
    http.post<DjSuggestResponse>(`${room(roomId)}/dj/suggest`, { prompt: ask.prompt || null, intent: ask.intent ?? null }, AI_TIMEOUT),

  // catalog
  search: (q: string, signal?: AbortSignal) =>
    http.get<SearchResponse>('/catalog/search', { query: { q, limit: 25 }, signal, ...CATALOG_TIMEOUT }),
  track: (trackRef: string) => http.get<CatalogTrackDto>(`/catalog/tracks/${encodeURIComponent(trackRef)}`),

  // speakers
  pairingCode: (roomId: Guid, kind: SpeakerKind) =>
    http.post<PairingCodeDto>(`${room(roomId)}/speakers/pairing-code`, { kind }),
  thisDevice: (roomId: Guid, name: string) =>
    http.post<PairSpeakerResponse>(`${room(roomId)}/speakers/this-device`, undefined, { query: { name } }),
  speakers: (roomId: Guid) => http.get<SpeakerDto[]>(`${room(roomId)}/speakers`),
  unpairSpeaker: (roomId: Guid, speakerId: Guid) => http.delete<void>(`${room(roomId)}/speakers/${speakerId}`),
};
