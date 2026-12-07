# Africa's Talking phone verification

Shop-owner and customer registration can require a one-time SMS code. The feature is
off by default, so registration and login behave as before until the Africa's Talking
account is funded and the settings below are in place.

When it is on, the app asks AuthService whether verification is enabled and shows code
entry on both registration forms. Codes expire after five minutes and allow five failed
attempts. Each phone can request five codes a day, with 60 seconds between requests. The
API Gateway also limits code requests per client IP. OTP records use the existing
`otp_codes` table, so no database migration is needed.

## GitHub production secrets

The deploy workflow passes these to AuthService (see `docker-compose.prod.yml`):

| Secret | Value |
| --- | --- |
| `PROD_AFRICASTALKING_USERNAME` | The Africa's Talking app username. Use `sandbox` to test with the AT simulator: no real SMS is sent. |
| `PROD_AFRICASTALKING_API_KEY` | The API key for that app (sandbox and live apps have different keys) |
| `PROD_AFRICASTALKING_SENDER_ID` | Optional approved sender ID. Leave it unset to use the account's default route. |
| `PROD_PHONE_VERIFICATION_HASH_KEY` | At least 32 random characters, used to hash stored codes, e.g. `openssl rand -base64 48`. Don't change it while codes are outstanding. |
| `PROD_PHONE_VERIFICATION_ENABLED` | `true` to require codes for new shop-owner and customer registrations. Leave unset or `false` until a test SMS has arrived. |

AuthService refuses to start when verification is enabled without the username, API key
and a long enough hash key. To stop that taking sign-in down, the deploy fails before
touching the server if `PROD_PHONE_VERIFICATION_ENABLED` is `true` and any of them is
missing.

## Important updates by SMS

The same account also texts important updates to people a phone push can't reach (the app
isn't installed, or notifications are off): order placed, dispatched or delivered, payout
paid or failed, a document rejected, and an account verified. Chat, group-buy and other
notifications are never texted. Each update is capped at 459 plain characters. Messages
longer than one SMS segment may be billed as multiple segments by the provider.

| Secret | Value |
| --- | --- |
| `PROD_SMS_NOTIFICATIONS_ENABLED` | `true` to send them. Off when unset. |
| `PROD_SMS_DAILY_LIMIT` | Optional. Most SMS per day across everyone. Defaults to `300`. Each person also gets at most 5 a day. |

The counts are kept in memory, so restarting the notification service resets them for
that day.

## Announcements (admin console → SMS Announcements)

Admins can text an announcement to shop owners, customers or both. It is direct marketing
(POPIA s69), so it only goes to shop owners who ticked news and offers when registering
and customers who agreed to marketing. Every SMS ends with "Reply STOP to opt out." and
is capped at 459 characters including the opt-out line, matching SMSPortal's maximum message
length. Messages may use multiple SMS segments and incur additional provider charges.

When someone replies STOP, Africa's Talking calls SpazaSure, which turns marketing off for
every account with that number and records it. To set this up:

1. Add a GitHub secret `PROD_SMS_OPT_OUT_KEY`: a long random value, letters and digits only.
2. In the Africa's Talking dashboard, go to SMS → Callback URLs, and set **Bulk SMS Opt Out** to
   `https://api.spazasure.co.za/api/sms/opt-out?key=<the same value>`.

Opt-out replies need a sender ID or short code that accepts replies; ask Africa's Talking
which one your account uses.

## Going live

1. In the Africa's Talking dashboard, top up the live account and check the South
   African route, the price per SMS, and whether you need an approved sender ID.
2. Add the username, API key and hash key secrets, with `PROD_PHONE_VERIFICATION_ENABLED`
   still unset, and redeploy.
3. Optional: test first with `PROD_AFRICASTALKING_USERNAME=sandbox` and the sandbox API
   key. Set enabled to `true`, register in the app with a test number, and read the code in
   the sandbox simulator at simulator.africastalking.com.
4. Switch to the live username and key, set `PROD_PHONE_VERIFICATION_ENABLED` to `true`,
   redeploy, and register with a real phone on each network (Vodacom, MTN, Cell C, Telkom).
5. If codes don't arrive, set `PROD_PHONE_VERIFICATION_ENABLED` back to `false` and
   redeploy. Registration works as before.
