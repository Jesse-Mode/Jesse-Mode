// Jesse Mode Pro: the settings of the server. None of these values is secret.
// Addresses and ids come from services.json (tools/links.js writes them to links.json before every publish).
// The secret ones (Paddle API key, webhook secret, signing key, service account) are Netlify environment variables, see README.md.
'use strict';
const links = require('./links.json');

const config = {
  // the mark on every payment made here. The Paddle account is shared with other products: their news is left alone
  app: 'jessemode',

  // 'sandbox' while testing with Paddle's test cards, 'production' when selling for real
  paddleEnv: links.paddle.env,
  // Paddle price ids (Paddle > Catalog > Products > Jesse Mode Pro > Prices)
  prices: links.paddle[links.paddle.env],

  // The page that opens Paddle's checkout (pages/checkout). Also the "Default payment link" in Paddle > Checkout > Checkout settings.
  checkoutPage: links.pay + '/checkout/',

  // Only sign-ins made for these three applications are accepted: one made for any other program is refused
  googleClientId: links.signIn.googleClientId,
  discordId: links.signIn.discordId,
  microsoftId: links.signIn.microsoftId.toLowerCase(),

  // The Firestore database of the project (the community library uses the same one)
  database: links.firebase.database,

  splits: 15,          // One Sound: how many sounds one Pro account (monthly or yearly) can split into voice and music (each run costs about $0.01 on Replicate, a long sound takes up to 3) ...
  splitsMax: 60,       // ... and one Pro Max account (the one-time purchase, the "lifetime" plan)
  splitDays: 30,       // ... in this many days, counted from the first one. Then it starts again.
  splitSeconds: 300,   // the longest sound that can be split. The program says so too: SplitPieces.Longest in src/Split.cs
  captionsPerDay: 20,  // Clip to post: how many clips one Pro account can have captions written for, per day
  captionSeconds: 190, // the longest clip that gets captions (a clip is at most 3 minutes)
  reportsPerDay: 3, reportsPerIpDay: 20, reportsAllDay: 150, // problem reports: from one computer, from one internet address, and in all, per day
  libraryPerDay: 20, libraryPerIpDay: 60, libraryAllDay: 500, // sounds sent to the community library, counted the same way
  refundDays: 7,       // cancel with a full refund only this many days after paying
  trialDays: 0,        // no Paddle trial (0): the program is free to use. With a trial, add monthlyTrial and yearlyTrial to the prices
  reportTo: links.support, // problem reports from the app are emailed here (Resend, RESEND_API_KEY)
  offlineDays: 5,      // a licence works this long without the internet, then the program must check again

  // Microsoft Store (optional). Leave tenant empty to turn it off: Store purchases then still work in the
  // Store version of the program, but refunds of Store purchases go through Microsoft.
  store: {
    tenant: '',        // Microsoft Entra tenant id
    clientId: '',      // the Entra app registered in Partner Center > Account settings > Azure AD applications
    // Store id of each add-on -> plan
    products: { /* '9NXXXXXXXXXX': 'monthly', '9NYYYYYYYYYY': 'yearly', '9NZZZZZZZZZZ': 'lifetime' */ }
  }
};
module.exports = config;
