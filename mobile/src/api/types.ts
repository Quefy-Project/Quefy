/** Mirror of backend `Contracts/Dtos.cs` (see docs/api-and-realtime.md §6). Enums are camelCase strings. */
export type Guid = string;
export type RoomRole = "guest" | "coHost" | "host";
export type RoomStatus = "active" | "ended";
export type VibePolicy = "off" | "warn" | "approve";
export type QueueItemStatus = "pending" | "awaitingApproval" | "next" | "playing" | "played" | "skipped" | "removed" | "rejected";
export type QueueItemSource = "guest" | "host" | "aiDj";
export type EndReason = "completed" | "skippedByVote" | "skippedByHost" | "skippedByOwner" | "removedByOwner"
  | "removedByHost" | "rejected" | "speakerError" | "replacedOnSpeaker";
export type VibeVerdict = "unknown" | "checking" | "fits" | "borderline" | "off";
export type SpeakerKind = "spotifyBridge" | "preview";

export interface UserDto { id: Guid; displayName: string; avatarColor: string; locale: string | null }
export interface PersonDto { id: Guid; displayName: string; avatarColor: string }
export interface AuthResponse { accessToken: string; accessTokenExpiresAt: string; refreshToken: string; refreshTokenExpiresAt: string; user: UserDto }
export interface MyRoomDto { roomId: Guid; code: string; name: string; role: RoomRole; isActive: boolean; memberCount: number; joinedAt: string; lastActiveAt: string }

export interface RoomSettings {
  maxPendingPerGuest: number;   // 1–20 (3)
  addCooldownSeconds: number;   // 0–600 (20)
  skipRatio: number;            // 0.3–0.9 (0.5)
  allowExplicit: boolean;       // (true)
  maxTrackMinutes: number;      // 3–30 (10)
  recentRepeatMinutes: number;  // 0–720 (60)
  vibePolicy: VibePolicy;       // (warn)
  autoFill: boolean;            // AI DJ (true)
  guestsCanAdd: boolean;        // (true)
  maxMembers: number;           // 2–500 (150)
  aiBudget: number;             // 0–5000 (400)
}
export interface CreateRoomRequest { name: string; vibePreset?: string | null; vibePrompt?: string | null; settings?: RoomSettings | null }
export interface RoomDto { id: Guid; code: string; name: string; hostUserId: Guid; status: RoomStatus; settings: RoomSettings;
  settingsRevision: number; createdAt: string; endedAt: string | null; inviteUrl: string; version: number }
export interface RoomPreviewDto { id: Guid; code: string; name: string; host: PersonDto; memberCount: number; isActive: boolean;
  nowPlaying: TrackDto | null; vibeName: string | null; myRole: RoomRole | null; isBanned: boolean }
export interface JoinRoomResponse { roomId: Guid; role: RoomRole; rejoined: boolean }
export interface MemberDto { userId: Guid; displayName: string; avatarColor: string; role: RoomRole; isOnline: boolean; joinedAt: string; tracksAdded: number }
export interface MembersDto { version: number; members: MemberDto[]; activeListeners: number }

export interface TrackDto { ref: string; title: string; artist: string; album: string | null; durationMs: number; artworkUrl: string | null;
  artworkSmallUrl: string | null; artworkColor: string | null; explicit: boolean; bpm: number | null; releaseYear: number | null }
export interface RankFactor { kind: "votes" | "waiting" | "ownerOrdinal" | "airtime" | "offVibe" | "pinned" | "aiDj"; value: number; detail: number | null }
export interface VibeMatchDto { score: number | null; verdict: VibeVerdict; reason: string | null }
export interface QueueItemDto { id: Guid; track: TrackDto; status: QueueItemStatus; source: QueueItemSource; addedBy: PersonDto; addedAt: string;
  position: number | null; score: number | null; factors: RankFactor[]; upvotes: number; downvotes: number; upvoterIds: Guid[];
  downvoterIds: Guid[]; vibe: VibeMatchDto; isPinned: boolean; aiNote: string | null; startedAt: string | null; endedAt: string | null;
  endReason: EndReason | null }
export interface QueueDto { version: number; items: QueueItemDto[] /* primed "next" first (position 0), then ranked */; awaitingApproval: QueueItemDto[] }

export interface SkipStatusDto { votes: number; threshold: number; activeListeners: number; voterIds: Guid[] }
export interface SpeakerStatusDto { id: Guid; kind: SpeakerKind; name: string; isOnline: boolean; lastSeenAt: string }
export interface ExternalTrackDto { title: string; artist: string; artworkUrl: string | null }
export interface PlaybackDto { version: number; current: QueueItemDto | null; isPlaying: boolean; positionMs: number; durationMs: number;
  serverTime: string; skip: SkipStatusDto | null; speaker: SpeakerStatusDto | null; external: ExternalTrackDto | null }

export interface ValueRange { min: number; max: number }
export interface VibeProfile { name: string; summary: string; energy: ValueRange | null; valence: ValueRange | null; danceability: ValueRange | null;
  acousticness: ValueRange | null; tempo: ValueRange | null; includeGenres: string[]; excludeGenres: string[]; yearFrom: number | null;
  yearTo: number | null; keywords: string[] }
export interface VibeDto { id: Guid; presetKey: string | null; prompt: string | null; profile: VibeProfile; compiledBy: "preset" | "llm" | "heuristic"; createdAt: string }
export interface VibeStateDto { version: number; vibe: VibeDto | null; policy: VibePolicy }
export interface VibePresetDto { key: string; profile: VibeProfile }

export interface RoomSnapshotDto { version: number; room: RoomDto; myRole: RoomRole; members: MembersDto; queue: QueueDto;
  playback: PlaybackDto; vibe: VibeStateDto; serverTime: string }

export interface CatalogTrackDto { ref: string; title: string; artist: string; album: string | null; durationMs: number;
  artworkUrl: string | null; artworkSmallUrl: string | null; explicit: boolean }
export interface SearchResponse { query: string; items: CatalogTrackDto[] }

export interface PairingCodeDto { code: string; expiresAt: string; kind: SpeakerKind; serverUrl: string }
export interface PairSpeakerResponse { speakerId: Guid; roomId: Guid; roomName: string; kind: SpeakerKind; accessToken: string; expiresAt: string; hubPath: string }
export interface SpeakerDto { id: Guid; kind: SpeakerKind; name: string; pairedAt: string; lastSeenAt: string; isOnline: boolean }
export interface SpeakerCommand { type: "play" | "queueNext" | "clearNext" | "pause" | "resume" | "stop"; itemId: Guid | null; uri: string | null;
  previewUrl: string | null; title: string | null; artist: string | null; artworkUrl: string | null; durationMs: number | null;
  positionMs: number | null; isrc: string | null }
export interface SpeakerStateReport { uri: string | null; itemId: Guid | null; positionMs: number; durationMs: number; isPlaying: boolean;
  title: string | null; artist: string | null; artworkUrl: string | null }

export interface DjSuggestionDto { track: CatalogTrackDto; reason: string | null }
export interface DjSuggestResponse { source: "llm" | "related"; items: DjSuggestionDto[] }
export type DjIntent = "similar" | "energy" | "surprise";
export interface NoticeDto { kind: string; roomId: Guid; itemId: Guid | null; trackTitle: string | null; detail: string | null }

/** Live reaction (room hub `reaction` event; sent with hub method `React(roomId, kind)`). Ephemeral. */
export type ReactionKind = "heart" | "fire" | "clap" | "party" | "wow";
export interface ReactionDto { roomId: Guid; kind: ReactionKind; by: PersonDto; itemId: Guid | null; at: string }

/** GET /rooms/{id}/recap: the party in numbers (members, also after the party ended). */
export interface RecapTrackDto { track: TrackDto; addedBy: PersonDto | null; source: QueueItemSource; upvotes: number; downvotes: number; startedAt: string | null }
export interface RecapPersonDto { person: PersonDto; songsPlayed: number; upvotesReceived: number }
export interface RecapDto { roomId: Guid; name: string; code: string; isActive: boolean; createdAt: string; endedAt: string | null;
  songsPlayed: number; minutesPlayed: number; people: number; votesCast: number; aiDjSongs: number; vibeName: string | null;
  topTracks: RecapTrackDto[]; topContributors: RecapPersonDto[]; firstSong: RecapTrackDto | null; lastSong: RecapTrackDto | null }
export interface ProblemDetails { type: string; title: string; status: number; detail?: string; code: string; traceId: string; [extra: string]: unknown }
