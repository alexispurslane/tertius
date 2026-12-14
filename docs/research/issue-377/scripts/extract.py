# extract.py <films...>: makes the caches of each film (lib377.py) and prints the frames read.
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib377 import strips
for f in sys.argv[1:]:
    print(os.path.basename(f), strips(f).shape, flush=True)
