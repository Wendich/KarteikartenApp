/**
 * api.js
 *
 * Thin wrapper around fetch() for all REST calls to the server.
 * All methods return parsed JSON or throw an Error with a human-readable message.
 *
 * The auth token is stored in localStorage and automatically attached to
 * every request via the Authorization header.
 */

const API = (() => {

  // ── token storage ──────────────────────────────────────────────────────────

  const TOKEN_KEY     = 'lan_games_token';
  const OLD_TOKEN_KEY = 'monopoly_token';

  function getToken() {
    let token = localStorage.getItem(TOKEN_KEY);
    if (!token) {
      token = localStorage.getItem(OLD_TOKEN_KEY);
      if (token) {
        localStorage.setItem(TOKEN_KEY, token);
        localStorage.removeItem(OLD_TOKEN_KEY);
      }
    }
    return token;
  }
  function setToken(token)  { localStorage.setItem(TOKEN_KEY, token); }
  function clearToken() {
    localStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(OLD_TOKEN_KEY);
  }

  // ── base fetch helper ──────────────────────────────────────────────────────

  async function request(method, path, body) {
    const headers = { 'Content-Type': 'application/json' };
    const token   = getToken();
    if (token) headers['Authorization'] = `Bearer ${token}`;

    const res = await fetch(path, {
      method,
      headers,
      body: body !== undefined ? JSON.stringify(body) : undefined,
    });

    const data = await res.json().catch(() => ({ error: 'Invalid server response' }));

    if (!res.ok) {
      throw new Error(data.error || `HTTP ${res.status}`);
    }

    return data;
  }

  const get    = (path)        => request('GET',  path);
  const post   = (path, body)  => request('POST', path, body);

  // ── auth ───────────────────────────────────────────────────────────────────

  async function register(username, password) {
    const data = await post('/spiele/brettspiele/api/auth/register', { username, password });
    setToken(data.token);
    return data.user;
  }

  async function login(username, password) {
    const data = await post('/spiele/brettspiele/api/auth/login', { username, password });
    setToken(data.token);
    return data.user;
  }

  function logout() {
    clearToken();
  }

  async function getMe() {
    return get('/spiele/brettspiele/api/auth/me');
  }

  // ── games ──────────────────────────────────────────────────────────────────

  async function listGames() {
    return get('/spiele/brettspiele/api/games');
  }

  async function listSavedGames() {
    return get('/spiele/brettspiele/api/games/saved');
  }

  async function listMyActiveGames() {
    return get('/spiele/brettspiele/api/games/mine');
  }

  async function deleteGame(gameId) {
    return request('DELETE', `/spiele/brettspiele/api/games/${gameId}`);
  }

  async function createGame(name, gameType = 'monopoly', configOverrides = {}) {
    return post('/spiele/brettspiele/api/games', { name, gameType, configOverrides });
  }

  async function joinGame(gameId) {
    return post(`/spiele/brettspiele/api/games/${gameId}/join`);
  }

  async function getGame(gameId) {
    return get(`/spiele/brettspiele/api/games/${gameId}`);
  }

  async function startGame(gameId) {
    return post(`/spiele/brettspiele/api/games/${gameId}/start`);
  }

  async function saveGame(gameId) {
    return post(`/spiele/brettspiele/api/games/${gameId}/save`);
  }

  // ── game types & config ────────────────────────────────────────────────────

  async function getGameTypes() {
    return get('/spiele/brettspiele/api/games/types');
  }

  async function getGameTypeConfig(gameType) {
    return get(`/spiele/brettspiele/api/games/types/${encodeURIComponent(gameType)}/config`);
  }

  async function getDefaultConfig() {
    return get('/spiele/brettspiele/api/games/config/default');
  }

  async function getGameTypeHelp(gameType) {
    return get(`/spiele/brettspiele/api/games/types/${encodeURIComponent(gameType)}/help`);
  }

  // ── token helpers for use by socket-client ─────────────────────────────────

  return {
    getToken, setToken, clearToken,
    register, login, logout, getMe,
    listGames, listSavedGames, listMyActiveGames, deleteGame,
    createGame, joinGame, getGame, startGame, saveGame,
    getGameTypes, getGameTypeConfig, getDefaultConfig, getGameTypeHelp,
  };

})();
