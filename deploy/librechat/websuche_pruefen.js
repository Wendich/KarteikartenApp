require('module-alias').addAlias('~', '/app/api');
const fs = require('fs');
const yaml = require('js-yaml');
const mongoose = require('mongoose');
mongoose.set('autoCreate', false);
mongoose.set('autoIndex', false);
require('@librechat/data-schemas').createModels(mongoose);
const { configSchema } = require('librechat-data-provider');
const { loadWebSearchAuth } = require('@librechat/api');
const { loadAuthValues } = require('/app/api/server/services/Tools/credentials');

async function tavily(path, key, payload) {
  const response = await fetch(`https://api.tavily.com/${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${key}` },
    body: JSON.stringify(payload),
    signal: AbortSignal.timeout(30000),
  });
  console.log(`Tavily ${path}: HTTP ${response.status}`);
  if (!response.ok) {
    throw new Error(`Tavily ${path} meldet HTTP ${response.status}`);
  }
  const data = await response.json();
  if (!Array.isArray(data.results) || data.results.length === 0) {
    throw new Error(`Tavily ${path} hat keine Ergebnisse geliefert`);
  }
  console.log(`Tavily ${path}: ${data.results.length} Ergebnisse`);
  return data;
}

async function pruefen() {
  await mongoose.connect(process.env.MONGO_URI, { autoCreate: false, autoIndex: false });
  try {
    const collection = mongoose.connection.db.collection('pluginauths');
    const filter = { pluginKey: 'web_search', authField: 'TAVILY_API_KEY' };
    if (await collection.countDocuments(filter) !== 1) {
      throw new Error('Der Test benoetigt genau einen eindeutig zugeordneten Tavily-Eintrag');
    }
    const auth = await collection.findOne(filter, { projection: { userId: 1 } });
    const config = configSchema.parse(yaml.load(fs.readFileSync('/app/librechat.yaml', 'utf8')));
    const result = await loadWebSearchAuth({
      userId: String(auth.userId),
      loadAuthValues,
      webSearchConfig: config.webSearch,
      throwError: true,
    });
    console.log('Native Websuche-Authentifizierung:', result.authenticated);
    if (!result.authenticated || typeof result.authResult.tavilyApiKey !== 'string') {
      throw new Error('Gespeicherter Tavily-Schluessel nicht nativ verwendbar');
    }
    console.log('Suchanbieter:', result.authResult.searchProvider,
      'Scraper:', result.authResult.scraperProvider, 'Reranker:', result.authResult.rerankerType);
    await tavily('search', result.authResult.tavilyApiKey, {
      query: 'Monero official downloads getmonero.org',
      max_results: 2,
      search_depth: 'basic',
    });
    const extracted = await tavily('extract', result.authResult.tavilyApiKey, {
      urls: ['https://www.getmonero.org/downloads/'],
      extract_depth: 'basic',
    });
    if (!extracted.results.some(r => typeof r.raw_content === 'string' && r.raw_content.length > 0)) {
      throw new Error('Tavily Extract hat keinen Seiteninhalt geliefert');
    }
    console.log('Suche und Seitenextraktion erfolgreich; kein Schluessel wurde ausgegeben.');
  } finally {
    await mongoose.disconnect();
  }
}

pruefen().then(() => process.exit(0)).catch(error => {
  console.error('Websuche-Test fehlgeschlagen:', error.name,
    error.message.replace(/tvly-[A-Za-z0-9_-]+/g, '[geschuetzt]'));
  process.exit(1);
});
