# QA code review (HK-039): #309, the phone decode toggle, Developer head `0c31688a`

Reviewed-commit: 0c31688adef658f030462026f4109a5fcf3806ef
Verdict: APPROVED

One commit on `b2f9b381`, `web/css/app.css` only, inside the both-phones media query.

- The button paints no fill of its own; `::before` draws a 1.4rem pill behind the text (the desktop pill's height). The button stays the 44 px target; no click behaviour changes; no new literal colour.
- Asked for by the Captain from his second phone look: "The decoding button is too large."
- Developer's figures (not repeated here): visible pill 19.6 px, a tap 20 px above and below its centre hits the button, desktop boxes unchanged, node tests 153 of 153, Web tests 471.

## Not covered

The Captain's phone browser is Firefox; the layout measurements so far were made in Chrome.
