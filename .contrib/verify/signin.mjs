import { createHash } from 'node:crypto';

// Solves the sign-in challenge the way the login page does
export async function solve(base) {
  const { algorithm, challenge, maxnumber, maxNumber, salt, signature } = await (await fetch(`${base}/api/auth/altcha`)).json();
  for (let number = 0; number <= (maxnumber ?? maxNumber); number++)
    if (createHash('sha256').update(salt + number).digest('hex') === challenge)
      return Buffer.from(JSON.stringify({ algorithm, challenge, number, salt, signature })).toString('base64');
  throw new Error('No solution for the sign-in challenge');
}
