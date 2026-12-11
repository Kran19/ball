'use strict';

/**
 * Authoritative ten-pin bowling rules engine shared by Playzo Bowling multiplayer server.
 * Mirrors Assets/Scripts/BowlingScorer.cs exactly for both 5-frame and 10-frame matches.
 */

const FULL_RACK_MASK = 0x3FF; // 10 bits: pins 0..9

function popcount10(mask) {
  let m = mask & FULL_RACK_MASK;
  let c = 0;
  while (m) {
    c += m & 1;
    m >>= 1;
  }
  return c;
}

function computeFrameTotals(rolls, numFrames) {
  const out = new Array(numFrames).fill(null);
  let i = 0;
  let running = 0;

  for (let f = 0; f < numFrames; f++) {
    if (i >= rolls.length) {
      out[f] = null;
      continue;
    }

    const isLast = f === numFrames - 1;
    let frameScore;
    let adv;

    if (rolls[i] === 10) {
      adv = 1;
      if (i + 1 >= rolls.length || i + 2 >= rolls.length) {
        out[f] = null;
        if (!isLast) i += 1;
        continue;
      }
      frameScore = 10 + rolls[i + 1] + rolls[i + 2];
    } else {
      if (i + 1 >= rolls.length) {
        out[f] = null;
        continue;
      }
      adv = 2;
      if (rolls[i] + rolls[i + 1] === 10) {
        if (i + 2 >= rolls.length) {
          out[f] = null;
          if (!isLast) i += 2;
          continue;
        }
        frameScore = 10 + rolls[i + 2];
      } else {
        frameScore = rolls[i] + rolls[i + 1];
      }
    }

    running += frameScore;
    out[f] = running;
    i += adv;
  }

  return out;
}

function getTotal(rolls, numFrames) {
  const totals = computeFrameTotals(rolls, numFrames);
  let last = 0;
  for (let i = 0; i < totals.length; i++) {
    if (totals[i] !== null) last = totals[i];
  }
  return last;
}

function createInitialMatchState(matchFrames, hostName, guestName) {
  const nf = matchFrames === 5 ? 5 : 10;
  return {
    matchFrames: nf,
    names: [hostName || 'Player 1', guestName || 'Player 2'],
    phase: 'WAITING_THROW', // WAITING_THROW | BALL_ROLLING | MATCH_OVER
    currentFrame: 1,        // 1..nf
    currentShot: 1,         // 1..3
    activeSeat: 0,          // 0 = host, 1 = guest
    isFreshRack: true,
    standingMask: FULL_RACK_MASK,
    rolls: [[], []],
    frameRolls: [
      Array.from({ length: nf }, () => []),
      Array.from({ length: nf }, () => []),
    ],
    strikeStreak: [0, 0],
    scores: [0, 0],
    matchOver: false,
    winnerSeat: -1, // 0, 1, or -1 (tie / undecided)
    seq: 1,
  };
}

/**
 * Validates and applies an authoritative shot result from activeSeat.
 * Ensures knocked count strictly matches standing pins actually knocked down.
 */
function applyAuthoritativeShot(state, seat, reportedKnocked, reportedFallenMask, wasGutter) {
  if (state.matchOver || state.phase === 'MATCH_OVER') {
    return { error: 'Match is already complete' };
  }
  if (seat !== state.activeSeat) {
    return { error: 'Not your turn' };
  }

  const prevStanding = state.standingMask & FULL_RACK_MASK;
  const maxPossible = popcount10(prevStanding);

  // Derive authoritative fallen mask & knocked count clamped strictly to previously standing pins
  let validFallenMask = (Number(reportedFallenMask) || 0) & prevStanding;
  let knocked = popcount10(validFallenMask);

  // If client reported knocked without mask bits (defensive fallback), validate strictly <= maxPossible
  if (knocked === 0 && Number(reportedKnocked) > 0) {
    const clamped = Math.max(0, Math.min(maxPossible, Math.round(Number(reportedKnocked))));
    let remaining = clamped;
    for (let i = 0; i < 10 && remaining > 0; i++) {
      if ((prevStanding & (1 << i)) !== 0) {
        validFallenMask |= 1 << i;
        remaining--;
      }
    }
    knocked = clamped;
  }

  const standingAfter = prevStanding & ~validFallenMask;
  const left = popcount10(standingAfter);
  const cleared = left === 0;
  const fresh = state.isFreshRack;
  const isStrike = cleared && knocked === 10 && fresh;
  const isSpare = cleared && !isStrike;
  const gutter = Boolean(wasGutter) && knocked === 0;

  const frameIdx = state.currentFrame - 1;
  const curFr = state.frameRolls[seat][frameIdx];
  curFr.push(knocked);
  state.rolls[seat].push(knocked);

  if (isStrike) {
    state.strikeStreak[seat] += 1;
  } else {
    state.strikeStreak[seat] = 0;
  }

  state.scores[0] = getTotal(state.rolls[0], state.matchFrames);
  state.scores[1] = getTotal(state.rolls[1], state.matchFrames);

  const isLastFrame = state.currentFrame === state.matchFrames;
  const frameDone = isLastFrame
    ? (curFr.length === 3 || (curFr.length === 2 && curFr[0] < 10 && curFr[0] + curFr[1] < 10))
    : (curFr[0] === 10 || curFr.length === 2);

  const shotSummary = {
    actorSeat: seat,
    frame: state.currentFrame,
    shot: state.currentShot,
    knocked,
    fallenMask: validFallenMask,
    standingAfter,
    left,
    isStrike,
    isSpare,
    wasGutter: gutter,
    strikeStreak: state.strikeStreak[seat],
    frameDone,
    cleared,
  };

  if (!frameDone) {
    state.currentShot = curFr.length + 1;
    if (cleared) {
      state.isFreshRack = true;
      state.standingMask = FULL_RACK_MASK;
    } else {
      state.isFreshRack = false;
      state.standingMask = standingAfter;
    }
    state.phase = 'WAITING_THROW';
  } else {
    state.currentShot = 1;
    state.isFreshRack = true;
    state.standingMask = FULL_RACK_MASK;
    if (seat === 1) {
      state.currentFrame += 1;
    }
    state.activeSeat = 1 - seat;

    if (state.currentFrame > state.matchFrames) {
      state.matchOver = true;
      state.phase = 'MATCH_OVER';
      if (state.scores[0] > state.scores[1]) state.winnerSeat = 0;
      else if (state.scores[1] > state.scores[0]) state.winnerSeat = 1;
      else state.winnerSeat = -1;
    } else {
      state.phase = 'WAITING_THROW';
    }
  }

  state.seq += 1;

  return {
    shot: shotSummary,
    state: serializeMatchState(state),
  };
}

function serializeMatchState(state) {
  return {
    matchFrames: state.matchFrames,
    hostName: state.names[0],
    guestName: state.names[1],
    phase: state.phase,
    currentFrame: state.currentFrame,
    currentShot: state.currentShot,
    activeSeat: state.activeSeat,
    isFreshRack: state.isFreshRack,
    standingMask: state.standingMask,
    rolls0: state.rolls[0].slice(),
    rolls1: state.rolls[1].slice(),
    score0: state.scores[0],
    score1: state.scores[1],
    streak0: state.strikeStreak[0],
    streak1: state.strikeStreak[1],
    matchOver: state.matchOver,
    winnerSeat: state.winnerSeat,
    seq: state.seq,
  };
}

module.exports = {
  FULL_RACK_MASK,
  popcount10,
  computeFrameTotals,
  getTotal,
  createInitialMatchState,
  applyAuthoritativeShot,
  serializeMatchState,
};
