// The Netlify function: https://<your-site>.netlify.app/api/<route>  ->  core.js
import core from '../../core.js';
// Named here too, so Netlify packs firebase-admin with the function (it does not follow core.js's require calls)
import 'firebase-admin/app';
import 'firebase-admin/firestore';
import 'firebase-admin/auth';

// The program and the dashboard (sites/control, on another site) call it from anywhere
const CORS = {
  'Access-Control-Allow-Origin': '*',
  'Access-Control-Allow-Methods': 'POST, OPTIONS',
  'Access-Control-Allow-Headers': 'Content-Type, Authorization',
  'Access-Control-Max-Age': '86400'
};

export default async (request, context) => {
  if (request.method === 'OPTIONS') return new Response(null, { status: 204, headers: CORS });
  const path = new URL(request.url).pathname.replace(/^\/api(?=\/|$)/, '');
  const raw = request.method === 'POST' ? await request.text() : '';
  const out = await core.handle({ method: request.method, path, header: (h) => (/^x-nf-client-connection-ip$/i.test(h) && context && context.ip) || request.headers.get(h), raw });
  return new Response(JSON.stringify(out.body), { status: out.status, headers: { ...CORS, 'Content-Type': 'application/json' } });
};

export const config = { path: ['/api', '/api/*'] };
