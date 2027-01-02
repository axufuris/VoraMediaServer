import { expect, it } from 'vitest';
import { forDeviceVoice } from './spokenMarks';

it.each([
    ['<Run!> said the lamp.', '“Run!” said the lamp.'],
    ['The lamp said, <I know.>', 'The lamp said, “I know.”'],
    ['<<Stay here,>> it said.', '“Stay here,” it said.'],
    ['«Stay» ‹here› ⟨right⟩ {now}', '“Stay” “here” “right” “now”'],
    ['<5 minutes left>', '“5 minutes left”'],
    ['It said < 5 minutes left >', 'It said “ 5 minutes left ”'],
    ['I have 5 <7 is too many>', 'I have 5 “7 is too many”'],
    ['<I can\'t> I said', '“I can\'t” I said'],
    ['5 < 7', '5 < 7'],
    ['5 <= 7', '5 <= 7'],
    ['x>5, a<b', 'x>5, a<b'],
    ['Scores > 90 win', 'Scores > 90 win'],
    ['5 * 3 is #1', '5 * 3 is #1'],
    ['*Stop*, he _said_ f*ck', 'Stop, he said fck'],
    ['lamp_post', 'lamp post'],
    ['• One', 'One'],
    ['* * *', ''],
    ['###', ''],
    ['港へ行く', '港へ行く'],
    ['"Who?" he asked.', '"Who?" he asked.'],
])('gives a voice %s as %s', (written, spoken) => expect(forDeviceVoice(written)).toBe(spoken));
