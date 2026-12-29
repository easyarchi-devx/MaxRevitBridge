# Reproduces, line for line, what MaxToRevit.ms writes (header, layer table, polyface entities)
layers = ["MR_A1B2C3_T0", "MR_FFFFFF_T40"]
out = []
w = lambda s: out.append(s)
w("0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n0\nENDSEC\n")
w("0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLTYPE\n70\n1\n0\nLTYPE\n2\nCONTINUOUS\n70\n0\n3\nSolid line\n72\n65\n73\n0\n40\n0.0\n0\nENDTAB\n")
w("0\nTABLE\n2\nLAYER\n70\n%d\n" % (len(layers)+1))
w("0\nLAYER\n2\n0\n70\n0\n62\n7\n6\nCONTINUOUS\n")
for k in layers: w("0\nLAYER\n2\n%s\n70\n0\n62\n7\n6\nCONTINUOUS\n" % k)
w("0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n")
def poly(ln, vtx, tri):
    w("0\nPOLYLINE\n8\n%s\n66\n1\n10\n0.0\n20\n0.0\n30\n0.0\n70\n64\n71\n%d\n72\n%d\n" % (ln, len(vtx), len(tri)))
    for p in vtx: w("0\nVERTEX\n8\n%s\n10\n%.3f\n20\n%.3f\n30\n%.3f\n70\n192\n" % ((ln,)+p))
    for t in tri: w("0\nVERTEX\n8\n%s\n10\n0.0\n20\n0.0\n30\n0.0\n70\n128\n71\n%d\n72\n%d\n73\n%d\n74\n0\n" % ((ln,)+t))
    w("0\nSEQEND\n8\n%s\n" % ln)
# a box (12 tris), one hidden-edge triangle set
v = [(0,0,0),(1000,0,0),(1000,500,0),(0,500,0),(0,0,300),(1000,0,300),(1000,500,300),(0,500,300)]
t = [(1,3,2),(1,4,3),(5,6,7),(5,7,8),(1,2,6),(1,6,5),(2,3,7),(2,7,6),(3,4,8),(3,8,7),(4,1,5),(4,5,8)]
t = [(-a,-b,-c) for a,b,c in t]   # all edges hidden, like the "smooth" option
poly(layers[0], v, t[:8])
poly(layers[1], v, t[8:])
w("0\nENDSEC\n0\nEOF\n")
open("test.dxf","w").write("".join(out))
