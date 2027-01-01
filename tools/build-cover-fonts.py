import pathlib
import sys

from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

source, target = map(pathlib.Path, sys.argv[1:3])
for file in sorted(source.glob("literata-*-wght-normal.woff2")):
    font = instantiateVariableFont(TTFont(file), {"wght": 760}, updateFontNames=False)
    font.flavor = "woff2"
    font.save(target / file.name.replace("-wght-normal", "-cover"))
