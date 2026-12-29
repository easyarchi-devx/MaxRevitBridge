/*
=====================================================================
 Max -> Revit Bridge : 3ds Max exporter            v0.1.0
 Pure MAXScript (no Python / .NET dependency) so it behaves the same
 on every Max version from 2020 upward.

 RUN :  MAXScript menu > Run Script...   (or drag the file into a viewport)

 OUTPUT (per queued model, in the exchange folder):
     <name>.dxf          polyface meshes in millimetres, one layer per colour
     <name>.mrmanifest   plain text: category, polycounts, size, layer colours
 The Revit add-in reads these and builds the .rfa families.
=====================================================================
*/

global MR_Version = "0.5.0"
global MR_Categories = #("Furniture","Lighting Fixtures","Plumbing Fixtures","Generic Models","Casework","Planting","Entourage","Specialty Equipment","Electrical Fixtures")
global MR_Items = #()
global MR_Layers = Dictionary #string
global MR_UsedLayers = Dictionary #string
global MR_MatCache = Dictionary #string
global MR_Tris = 0
global MR_FoliageFallback = true
global MR_Override = undefined
global MR_Notes = #()
global MR_Tag = ""
global MR_MeshCache = Dictionary #integer
global MR_Methods = Dictionary #string
global MR_KeepN = true
global MR_Protect = true
global MR_Debug = Dictionary #string

struct MR_Item ( name, nodes, cat, faces, ovr, red )

------------------------------------------------------------------
-- small helpers
------------------------------------------------------------------
fn MR_f v = ( formattedPrint (v as float) format:".3f" )

fn MR_defaultDir = (
	local d = "C:\\MaxRevitBridge"
	try (
		local sf = (dotNetClass "System.Environment+SpecialFolder").MyDocuments
		d = ((dotNetClass "System.Environment").GetFolderPath sf) as string
		d = d + "\\MaxRevitBridge"
	) catch ()
	d
)

fn MR_mmFactor = ( 1.0 / (units.decodeValue "1.0mm") )

fn MR_safeName s = (
	local r = ""
	local bad = "\\/:*?\"<>|"
	for i = 1 to s.count do (
		local c = substring s i 1
		if (findString bad c) != undefined then r += "_" else r += c
	)
	if r == "" then r = "Model"
	r
)

fn MR_det m = ( dot (cross m.row1 m.row2) m.row3 )

fn MR_topOf o = (
	local h = o
	while (isGroupMember h) and (h.parent != undefined) do h = h.parent
	h
)

fn MR_hasAncestorIn o arr = (
	local res = false
	local p = o.parent
	while p != undefined and not res do (
		if (findItem arr p) > 0 then res = true
		p = p.parent
	)
	res
)

fn MR_collectGeo o out = (
	if isValidNode o then (
		if (not (isGroupHead o)) and (superClassOf o == GeometryClass) and (not o.isHidden) then (
			if canConvertTo o Editable_Mesh then append out o
		)
		for c in o.children do MR_collectGeo c out
	)
)

fn MR_fmtInt n = (
	local t = (n as integer) as string
	local out = ""
	local c = 0
	for i = t.count to 1 by -1 do (
		out = (substring t i 1) + out
		c += 1
		if c == 3 and i > 1 then (
			out = "," + out
			c = 0
		)
	)
	out
)

-- true triangle count of a node (getPolygonCount counts quads as 1 on editable-poly objects)
fn MR_triCount o = (
	local n = 0
	try ( n = (getTriMeshFaceCount o)[1] ) catch ( n = (getPolygonCount o)[1] )
	n
)

fn MR_countTris geo = (
	local n = 0
	for g in geo do n += MR_triCount g
	n
)

------------------------------------------------------------------
-- materials -> colour + transparency  ->  DXF layer name
------------------------------------------------------------------
fn MR_firstProp obj names = (
	local res = undefined
	for n in names while res == undefined do (
		try ( if isProperty obj n then res = getProperty obj n ) catch ()
	)
	res
)

fn MR_leaf mtl matID depth = (
	local r = mtl
	if mtl != undefined and depth < 6 then (
		if classOf mtl == MultiMaterial then (
			local n = mtl.numsubs
			local idx = 0
			for i = 1 to n while idx == 0 do ( if mtl.materialIDList[i] == matID then idx = i )
			if idx == 0 and n > 0 then idx = ((matID - 1) mod n) + 1
			if idx > 0 then r = MR_leaf (mtl.materialList[idx]) matID (depth + 1)
		)
		else if classOf mtl == Blend then r = MR_leaf (mtl.map1) matID (depth + 1)
		else if isProperty mtl #material1 then r = MR_leaf (mtl.material1) matID (depth + 1)
		else if isProperty mtl #baseMtl then r = MR_leaf (mtl.baseMtl) matID (depth + 1)
	)
	r
)

-- find the first real bitmap inside a texmap tree (looks through colour-correct, mix, composite ... nodes)
fn MR_findBitmapTex tex depth = (
	local res = undefined
	if tex != undefined and depth < 8 then (
		local hasFile = false
		try (
			if isProperty tex #filename then hasFile = (tex.filename != undefined and tex.filename != "")
		) catch ( hasFile = false )
		if hasFile then res = tex
		else (
			local n = 0
			try ( n = getNumSubTexmaps tex ) catch ( n = 0 )
			for i = 1 to n while res == undefined do (
				local st = undefined
				try ( st = getSubTexmap tex i ) catch ( st = undefined )
				if st != undefined then res = MR_findBitmapTex st (depth + 1)
			)
		)
	)
	res
)

-- average colour of the texture (linear light, gamma 2.2).
-- Skips transparent and near-black pixels and gives coloured pixels more weight, so a white/black/grey
-- background around a leaf shape does not wash the result out.
fn MR_texAvg tex = (
	local res = undefined
	try (
		local bt = MR_findBitmapTex tex 0
		if bt != undefined then (
			local fname = bt.filename
			local full = fname
			try (
				local f2 = mapPaths.getFullFilePath fname
				if f2 != undefined and f2 != "" then full = f2
			) catch ()
			if doesFileExist full then (
				local bm = openBitMap full
				if bm != undefined then (
					local w = bm.width
					local h = bm.height
					local ar = 0.0
					local ag = 0.0
					local ab = 0.0
					local wsum = 0.0
					local ur = 0.0
					local ug = 0.0
					local ub = 0.0
					local ucnt = 0
					for yy = 0 to 23 do (
						for xx = 0 to 23 do (
							local px = (getPixels bm [(xx * w / 24 + w / 48), (yy * h / 24 + h / 48)] 1)[1]
							local lr = (px.r / 255.0) ^ 2.2
							local lg = (px.g / 255.0) ^ 2.2
							local lb = (px.b / 255.0) ^ 2.2
							ur += lr
							ug += lg
							ub += lb
							ucnt += 1
							local pr = px.r
							local pg = px.g
							local pbl = px.b
							local mxv = amax pr pg pbl
							local mnv = amin pr pg pbl
							local okA = true
							try ( okA = (px.a >= 128) ) catch ()
							if okA and mxv > 12 then (
								local sat = (mxv - mnv) / mxv
								local wgt = 0.05 + sat * sat
								ar += wgt * lr
								ag += wgt * lg
								ab += wgt * lb
								wsum += wgt
							)
						)
					)
					close bm
					if wsum > 0.0 then (
						res = color (((ar / wsum) ^ (1.0 / 2.2)) * 255.0) (((ag / wsum) ^ (1.0 / 2.2)) * 255.0) (((ab / wsum) ^ (1.0 / 2.2)) * 255.0)
					)
					else if ucnt > 0 then (
						res = color (((ur / ucnt) ^ (1.0 / 2.2)) * 255.0) (((ug / ucnt) ^ (1.0 / 2.2)) * 255.0) (((ub / ucnt) ^ (1.0 / 2.2)) * 255.0)
					)
				)
			)
		)
	) catch ( res = undefined )
	res
)

-- returns #(r, g, b, transparencyPercent, "how the colour was decided")
fn MR_matInfo mtl wire = (
	local col = wire
	local tr = 0.0
	local src = "object wire colour (no material)"
	local mname = ""
	if mtl != undefined then (
		try ( mname = mtl.name ) catch ()
		src = "material colour"
		local c = MR_firstProp mtl #(#baseColor, #colorDiffuse, #diffuse, #base_color, #diffuse_color)
		if classOf c == Color then col = c
		local tex = MR_firstProp mtl #(#baseTexmap, #texmapDiffuse, #baseColorMap, #diffuseMap, #texmap_diffuse, #base_color_map)
		if tex != undefined then (
			local ac = MR_texAvg tex
			if ac != undefined then (
				col = ac
				src = "texture average"
			) else src = "material colour (texture could not be read)"
		)
		if classOf mtl == StandardMaterial then (
			tr = 100.0 - mtl.opacity
		) else (
			local lv = MR_firstProp mtl #(#levelRefract, #refractionAmount, #refractionLevel)
			if isKindOf lv Number then tr = amax tr (lv * 100.0)
			local rc = MR_firstProp mtl #(#refraction)
			if classOf rc == Color then tr = amax tr ((((rc.r + rc.g + rc.b) / 3.0) / 255.0) * 100.0)
			local tv = MR_firstProp mtl #(#transparency)
			if isKindOf tv Number then (
				if tv <= 1.0 then tr = amax tr (tv * 100.0) else tr = amax tr tv
			)
			local ov = MR_firstProp mtl #(#opacity)
			if isKindOf ov Number then (
				local op = ov
				if ov <= 1.0 then op = ov * 100.0
				tr = amax tr (100.0 - op)
			)
		)
	)

	-- grey/white foliage fallback: leaf-like material names that still came out colourless become green
	if MR_FoliageFallback then (
		local cr = col.r
		local cg = col.g
		local cb = col.b
		local mxv = amax cr cg cb
		local mnv = amin cr cg cb
		local sat = 0.0
		if mxv > 0 then sat = (mxv - mnv) / mxv
		if sat < 0.12 then (
			local nm = toLower mname
			local hit = false
			for pat in #("*leaf*", "*leaves*", "*frond*", "*foliage*", "*grass*", "*fern*", "*bush*", "*hedge*", "*needle*") do (
				if matchPattern nm pattern:pat then hit = true
			)
			for pat in #("*trunk*", "*bark*", "*stem*", "*wood*") do (
				if matchPattern nm pattern:pat then hit = false
			)
			if hit then (
				col = color 79 122 53
				src += "  -> grey, so foliage fallback green"
			)
		)
	)

	tr = amax 0.0 (amin 90.0 tr)
	local tq = (floor ((tr / 5.0) + 0.5)) * 5.0
	local ri = amax 0 (amin 255 (col.r as integer))
	local gi = amax 0 (amin 255 (col.g as integer))
	local bi = amax 0 (amin 255 (col.b as integer))
	#(ri, gi, bi, (tq as integer), src)
)

fn MR_hex2 v = ( formattedPrint (v as integer) format:"02X" )

-- short per-model tag so that every model gets its own layer names (a material change in Revit then only touches that model)
fn MR_makeTag nm = (
	local t = ""
	local table = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_ -.()"
	local alnum = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
	local h = 7
	for i = 1 to nm.count do (
		local ch = substring nm i 1
		local k = findString table ch
		if k == undefined then k = 70
		h = (mod (h * 31 + k) 65521) as integer
		if t.count < 10 and (findString alnum ch) != undefined then t += ch
	)
	if t == "" then t = "M"
	t + "_" + (formattedPrint h format:"04X")
)

fn MR_prefix = (
	if MR_Tag == "" then "MR_" else "MR_" + MR_Tag + "_"
)

fn MR_layerName o matID = (
	local ln = ""
	if MR_Override != undefined then (
		local ov = MR_Override
		ln = (MR_prefix()) + (MR_hex2 ov[1]) + (MR_hex2 ov[2]) + (MR_hex2 ov[3]) + "_T" + ((ov[4] as integer) as string)
		if MR_Layers[ln] == undefined then (
			MR_Layers[ln] = #((ov[1] as integer), (ov[2] as integer), (ov[3] as integer), (ov[4] as integer), "manual override")
			MR_Debug[ln] = "manual colour override"
		)
	) else (
		local leaf = MR_leaf (o.material) matID 0
		local key = ""
		if leaf == undefined then key = "W" + (o.wirecolor as string)
		else key = leaf.name + "|" + ((getHandleByAnim leaf) as string)
		local info = MR_MatCache[key]
		if info == undefined then (
			info = MR_matInfo leaf o.wirecolor
			MR_MatCache[key] = info
		)
		ln = (MR_prefix()) + (MR_hex2 info[1]) + (MR_hex2 info[2]) + (MR_hex2 info[3]) + "_T" + (info[4] as string)
		if MR_Layers[ln] == undefined then (
			MR_Layers[ln] = info
			local lname = "(no material)"
			if leaf != undefined then lname = leaf.name + " [" + ((classOf leaf) as string) + "]"
			MR_Debug[ln] = lname + "  =>  " + info[5]
		)
	)
	ln
)

fn MR_registerLayers g = (
	local mt = g.material
	if classOf mt == MultiMaterial then (
		for i = 1 to mt.numsubs do MR_layerName g (mt.materialIDList[i])
	) else MR_layerName g 1
)

------------------------------------------------------------------
-- DXF writer (R12 style polyface meshes: simplest, read by every CAD importer)
------------------------------------------------------------------
fn MR_writeHeader fs = (
	format "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n0\nENDSEC\n" to:fs
	format "0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLTYPE\n70\n1\n0\nLTYPE\n2\nCONTINUOUS\n70\n0\n3\nSolid line\n72\n65\n73\n0\n40\n0.0\n0\nENDTAB\n" to:fs
	format "0\nTABLE\n2\nLAYER\n70\n%\n" (MR_Layers.count + 1) to:fs
	format "0\nLAYER\n2\n0\n70\n0\n62\n7\n6\nCONTINUOUS\n" to:fs
	for k in MR_Layers.keys do format "0\nLAYER\n2\n%\n70\n0\n62\n7\n6\nCONTINUOUS\n" k to:fs
	format "0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n" to:fs
)

fn MR_writePoly fs ln vtx tri = (
	local ss = StringStream ""
	format "0\nPOLYLINE\n8\n%\n66\n1\n10\n0.0\n20\n0.0\n30\n0.0\n70\n64\n71\n%\n72\n%\n" ln vtx.count tri.count to:ss
	for p in vtx do (
		format "0\nVERTEX\n8\n%\n10\n%\n20\n%\n30\n%\n70\n192\n" ln (MR_f p.x) (MR_f p.y) (MR_f p.z) to:ss
	)
	for t in tri do (
		format "0\nVERTEX\n8\n%\n10\n0.0\n20\n0.0\n30\n0.0\n70\n128\n71\n%\n72\n%\n73\n%\n74\n0\n" ln (t.x as integer) (t.y as integer) (t.z as integer) to:ss
	)
	format "0\nSEQEND\n8\n%\n" ln to:ss
	format "%" (ss as string) to:fs
	MR_Tris += tri.count
	MR_UsedLayers[ln] = true
)

------------------------------------------------------------------
-- mesh acquisition (bake modifiers, reduce polycount)
------------------------------------------------------------------
fn MR_trySet obj names val = (
	for n in names do (
		try ( if isProperty obj n then setProperty obj n val ) catch ()
	)
)

fn MR_sampleCenter m xf = (
	local n = m.numverts
	local step = amax 1 (n / 500)
	local mnx = 1e20
	local mny = 1e20
	local mnz = 1e20
	local mxx = -1e20
	local mxy = -1e20
	local mxz = -1e20
	for i = 1 to n by step do (
		local p = getVert m i
		if xf != undefined then p = p * xf
		mnx = amin mnx p.x
		mny = amin mny p.y
		mnz = amin mnz p.z
		mxx = amax mxx p.x
		mxy = amax mxy p.y
		mxz = amax mxz p.z
	)
	[(mnx + mxx) / 2.0, (mny + mxy) / 2.0, (mnz + mxz) / 2.0]
)

fn MR_noteMethod name = (
	local c = MR_Methods[name]
	if c == undefined then c = 0
	MR_Methods[name] = c + 1
)

-- number of grid cells occupied by the vertices for a given cell size
fn MR_clusterCount vp mnx mny mnz cs = (
	local d = Dictionary #integer
	local inv = 1.0 / cs
	for p in vp do (
		local ix = amin 1023 ((floor ((p.x - mnx) * inv)) as integer)
		local iy = amin 1023 ((floor ((p.y - mny) * inv)) as integer)
		local iz = amin 1023 ((floor ((p.z - mnz) * inv)) as integer)
		d[ix + iy * 1024 + iz * 1048576] = 1
	)
	d.count
)

-- Guaranteed fallback: grid vertex-clustering decimation. Always reduces; lower quality than ProOptimizer.
fn MR_clusterMesh m goal = (
	local res = undefined
	local nv = m.numverts
	local nf = m.numfaces
	if nv > 8 and nf > 8 then (
		local vp = for i = 1 to nv collect (getVert m i)
		local mnx = 1e20
		local mny = 1e20
		local mnz = 1e20
		local mxx = -1e20
		local mxy = -1e20
		local mxz = -1e20
		for p in vp do (
			mnx = amin mnx p.x
			mny = amin mny p.y
			mnz = amin mnz p.z
			mxx = amax mxx p.x
			mxy = amax mxy p.y
			mxz = amax mxz p.z
		)
		local ext = amax (mxx - mnx) (amax (mxy - mny) (mxz - mnz))
		if ext > 0.0 then (
			local wantC = amax 8.0 (goal * 0.5)
			for attempt = 1 to 3 do (
				-- 1) find the cell size that gives about wantC clusters
				local lo = ext / 1000.0
				local hi = ext * 2.0
				for k = 1 to 9 do (
					local mid = sqrt (lo * hi)
					local cc = MR_clusterCount vp mnx mny mnz mid
					if cc > wantC then lo = mid else hi = mid
				)
				local inv = 1.0 / hi
				-- 2) cluster every vertex
				local cids = Dictionary #integer
				local remap = #()
				local sumx = #()
				local sumy = #()
				local sumz = #()
				local cnt = #()
				local ncl = 0
				for i = 1 to nv do (
					local p = vp[i]
					local ix = amin 1023 ((floor ((p.x - mnx) * inv)) as integer)
					local iy = amin 1023 ((floor ((p.y - mny) * inv)) as integer)
					local iz = amin 1023 ((floor ((p.z - mnz) * inv)) as integer)
					local key = ix + iy * 1024 + iz * 1048576
					local ci = cids[key]
					if ci == undefined then (
						ncl += 1
						ci = ncl
						cids[key] = ci
						append sumx 0.0
						append sumy 0.0
						append sumz 0.0
						append cnt 0
					)
					remap[i] = ci
					sumx[ci] += p.x
					sumy[ci] += p.y
					sumz[ci] += p.z
					cnt[ci] += 1
				)
				-- 3) keep the triangles that did not collapse
				local keepA = #()
				local keepB = #()
				local keepC = #()
				local keepM = #()
				for f = 1 to nf do (
					local fv = getFace m f
					local ca = remap[fv[1] as integer]
					local cb = remap[fv[2] as integer]
					local cc2 = remap[fv[3] as integer]
					if ca != cb and cb != cc2 and ca != cc2 then (
						append keepA ca
						append keepB cb
						append keepC cc2
						append keepM (getFaceMatID m f)
					)
				)
				local nk = keepA.count
				if nk > 0 and (nk <= (goal * 1.25) or attempt == 3) then (
					local nm = TriMesh()
					setMesh nm numverts:ncl numfaces:nk
					for i = 1 to ncl do (
						local px = sumx[i] / cnt[i]
						local py = sumy[i] / cnt[i]
						local pz = sumz[i] / cnt[i]
						setVert nm i [px, py, pz]
					)
					for j = 1 to nk do (
						local ia = keepA[j]
						local ib = keepB[j]
						local ic = keepC[j]
						local im = keepM[j]
						setFace nm j ia ib ic
						setFaceMatID nm j im
					)
					res = nm
					exit
				)
				if nk > 0 then wantC = amax 8.0 (wantC * goal / nk) else wantC = wantC * 2.0
			)
		)
	)
	res
)

-- Reduce the temporary mesh node 'tmp' towards 'goal' triangles. Order of attempts:
--  1) ProOptimizer (added through the modify panel; Calculate first, then the percentage, then verify/correct)
--  2) MultiRes
--  3) built-in vertex clustering (always works)
-- Every failure is printed to the Listener (F11). Returns a TriMesh, or undefined.
fn MR_reduce tmp goal = (
	local best = undefined
	local startTris = MR_triCount tmp
	local pct = 100.0
	if startTris > 0 then pct = amax 0.2 (amin 100.0 (((goal as float) / startTris) * 100.0))

	try (
		select tmp
		max modify mode
		local pm = ProOptimizer()
		modPanel.addModToSelection pm ui:on
		local pmod = tmp.modifiers[1]
		try ( modPanel.setCurrentObject pmod ) catch ()
		MR_trySet pmod #(#OptimizationMode) 0
		if MR_KeepN then MR_trySet pmod #(#KeepNormal, #KeepNormals) true
		if MR_Protect then MR_trySet pmod #(#LockUVBorders, #ProtectBorders, #LockBorders) true
		pmod.Calculate = true
		for pn = 1 to 3 do (
			pmod.VertexPercent = pct
			local m = snapshotAsMesh tmp
			local nf = m.numfaces
			if pn == 1 and nf > (startTris * 0.97) and goal < (startTris * 0.9) then (
				format "[Max>Revit] ProOptimizer made no change (% -> % triangles)\n" startTris nf
				try ( free m ) catch ()
				exit
			)
			best = m
			if nf > (goal * 1.12) then ( pct = amax 0.2 (pct * goal / nf) )
			else if nf < (goal * 0.7) then ( pct = amin 100.0 (pct * goal / nf) )
			else exit
		)
		if best != undefined then MR_noteMethod "ProOptimizer"
	) catch (
		best = undefined
		local em1 = getCurrentException()
		format "[Max>Revit] ProOptimizer failed: %\n" em1
	)

	if best == undefined then (
		try (
			try ( while tmp.modifiers.count > 0 do deleteModifier tmp 1 ) catch ()
			addModifier tmp (MultiRes())
			local mmod = tmp.modifiers[1]
			MR_trySet mmod #(#reqGenerate) true
			mmod.vertexPercent = pct
			local m2 = snapshotAsMesh tmp
			if m2.numfaces < (startTris * 0.97) then (
				best = m2
				MR_noteMethod "MultiRes"
			)
			else format "[Max>Revit] MultiRes made no change either\n"
		) catch (
			local em2 = getCurrentException()
			format "[Max>Revit] MultiRes failed: %\n" em2
		)
	)

	if best == undefined then (
		try (
			try ( while tmp.modifiers.count > 0 do deleteModifier tmp 1 ) catch ()
			local mc = snapshotAsMesh tmp
			best = MR_clusterMesh mc goal
			if best != undefined then MR_noteMethod "built-in clustering"
		) catch (
			local em3 = getCurrentException()
			format "[Max>Revit] clustering fallback failed: %\n" em3
		)
	)
	best
)

-- returns #(TriMesh, needsTransform)
fn MR_getMesh o useOpt gTarget = (
	local m = undefined
	if useOpt and gTarget > 20 then (
		local tmp = undefined
		try (
			tmp = snapshot o
			m = MR_reduce tmp gTarget
		) catch ( m = undefined )
		if tmp != undefined then ( try ( delete tmp ) catch () )
	)
	if m == undefined then m = snapshotAsMesh o

	-- snapshotAsMesh may return object-space or world-space vertices depending on version/node state:
	-- decide by comparing against the node's world bounding box.
	local bb = nodeGetBoundingBox o (matrix3 1)
	local cW = (bb[1] + bb[2]) / 2.0
	local cRaw = MR_sampleCenter m undefined
	local cTr = MR_sampleCenter m o.objecttransform
	local needXf = true
	if (distance cRaw cW) < (distance cTr cW) then needXf = false
	#(m, needXf)
)

------------------------------------------------------------------
-- reduced-mesh cache + "Apply quality" (so the queue can show the real reduced counts)
------------------------------------------------------------------
fn MR_getMeshCached o useOpt gTarget = (
	local key = getHandleByAnim o
	local c = MR_MeshCache[key]
	local r = undefined
	if c != undefined and c[3] == gTarget and c[4] == useOpt and c[5] == MR_KeepN and c[6] == MR_Protect then r = c
	else (
		r = MR_getMesh o useOpt gTarget
		MR_MeshCache[key] = #(r[1], r[2], gTarget, useOpt, MR_KeepN, MR_Protect)
	)
	r
)

fn MR_applyQuality items target pb lbl = (
	MR_MeshCache = Dictionary #integer
	MR_Methods = Dictionary #string
	MR_Notes = #()
	local oldSel = selection as array
	local n = items.count
	for i = 1 to n do (
		local itm = items[i]
		itm.red = undefined
		local geo = #()
		for nd in itm.nodes do ( if isValidNode nd then MR_collectGeo nd geo )
		local totalTris = 0
		local fixedTris = 0
		local bigTris = 0
		for g in geo do (
			local gt = MR_triCount g
			totalTris += gt
			if gt <= 300 then fixedTris += gt else bigTris += gt
		)
		itm.faces = totalTris
		local useOpt = (target > 0) and (totalTris > target) and (bigTris > 0)
		if not useOpt then itm.red = totalTris
		else (
			local ratio = amax 0.02 (amin 1.0 (((target - fixedTris) as float) / bigTris))
			local sumTris = 0
			for g in geo do (
				lbl.text = "(" + (i as string) + "/" + (n as string) + ")  reducing " + itm.name + " ..."
				try ( windows.processPostedMessages() ) catch ()
				local gTris = MR_triCount g
				local optNode = gTris > 300
				local gTarget = gTris
				if optNode then gTarget = (gTris * ratio) as integer
				try (
					local r = MR_getMeshCached g optNode gTarget
					local rm = r[1]
					sumTris += rm.numfaces
				) catch (
					local em = getCurrentException()
					format "[Max>Revit] could not reduce a node of '%': %\n" itm.name em
					sumTris += gTris
				)
			)
			itm.red = sumTris
			if sumTris > (target * 1.3) then append MR_Notes (itm.name + ":  " + (MR_fmtInt sumTris) + " triangles (target " + (MR_fmtInt target) + ")")
		)
		pb.value = 100.0 * i / n
	)
	try ( if oldSel.count > 0 then select oldSel else clearSelection() ) catch ()
)

------------------------------------------------------------------
-- emit one node into the open DXF
------------------------------------------------------------------
fn MR_emitNode fs o m xf flip pivOff mmf hideEdges = (
	local nf = m.numfaces
	local buckets = Dictionary #string
	local matCache = Dictionary #integer
	for f = 1 to nf do (
		local mid = getFaceMatID m f
		local ln = matCache[mid]
		if ln == undefined then (
			ln = MR_layerName o mid
			matCache[mid] = ln
		)
		local arr = buckets[ln]
		if arr == undefined then (
			arr = #()
			buckets[ln] = arr
		)
		append arr f
	)

	for ln in buckets.keys do (
		local faces = buckets[ln]
		local remap = Dictionary #integer
		local vtx = #()
		local tri = #()
		for fi in faces do (
			if (vtx.count + 3 > 30000) or (tri.count >= 16000) then (
				MR_writePoly fs ln vtx tri
				vtx = #()
				tri = #()
				remap = Dictionary #integer
			)
			local fv = getFace m fi
			local ids = #(0, 0, 0)
			for k = 1 to 3 do (
				local vi = fv[k] as integer
				local li = remap[vi]
				if li == undefined then (
					local p = getVert m vi
					if xf != undefined then p = p * xf
					p = (p - pivOff) * mmf
					append vtx p
					li = vtx.count
					remap[vi] = li
				)
				ids[k] = li
			)
			local vis = #(false, false, false)
			if not hideEdges then (
				vis[1] = getEdgeVis m fi 1
				vis[2] = getEdgeVis m fi 2
				vis[3] = getEdgeVis m fi 3
			)
			if flip then (
				ids = #(ids[1], ids[3], ids[2])
				vis = #(vis[3], vis[2], vis[1])
			)
			for k = 1 to 3 do ( if not vis[k] then ids[k] = -ids[k] )
			append tri [ids[1], ids[2], ids[3]]
		)
		if tri.count > 0 then MR_writePoly fs ln vtx tri
	)
)

------------------------------------------------------------------
-- export one queue item. Returns undefined on success, otherwise an error text.
------------------------------------------------------------------
fn MR_exportItem it fname target hideEdges pivotMode dir mmf = (
	local err = undefined
	local geo = #()
	for n in it.nodes do ( if isValidNode n then MR_collectGeo n geo )
	if geo.count == 0 then err = "no visible geometry (hidden or deleted objects?)"
	else (
		MR_Layers = Dictionary #string
		MR_UsedLayers = Dictionary #string
		MR_MatCache = Dictionary #string
		MR_Debug = Dictionary #string
		MR_Tris = 0
		MR_Override = it.ovr
		MR_Tag = MR_makeTag fname

		local mnx = 1e20
		local mny = 1e20
		local mnz = 1e20
		local mxx = -1e20
		local mxy = -1e20
		local mxz = -1e20
		local totalTris = 0
		local fixedTris = 0
		local bigTris = 0
		for g in geo do (
			local bb = nodeGetBoundingBox g (matrix3 1)
			mnx = amin mnx bb[1].x
			mny = amin mny bb[1].y
			mnz = amin mnz bb[1].z
			mxx = amax mxx bb[2].x
			mxy = amax mxy bb[2].y
			mxz = amax mxz bb[2].z
			local gt = MR_triCount g
			totalTris += gt
			if gt <= 300 then fixedTris += gt else bigTris += gt
			try ( MR_registerLayers g ) catch (
				local gn0 = g.name
				local em0 = getCurrentException()
				format "[Max>Revit] material read problem on '%': %\n" gn0 em0
			)
		)
		local pivOff = [0, 0, 0]
		if pivotMode == 1 then pivOff = [(mnx + mxx) / 2.0, (mny + mxy) / 2.0, mnz]
		if pivotMode == 2 then pivOff = [(mnx + mxx) / 2.0, (mny + mxy) / 2.0, (mnz + mxz) / 2.0]

		-- polycount budget: tiny parts keep their triangles, big parts share the rest
		local useOpt = (target > 0) and (totalTris > target) and (bigTris > 0)
		local ratio = 1.0
		if useOpt then (
			ratio = ((target - fixedTris) as float) / bigTris
			ratio = amax 0.02 (amin 1.0 ratio)
		)

		local safe = MR_safeName fname
		local dxfPath = dir + "\\" + safe + ".dxf"
		local fs = createFile dxfPath
		if fs == undefined then err = "cannot write to " + dxfPath
		else (
			local skipped = 0
			try (
				MR_writeHeader fs
				for g in geo do (
					try (
						local gTris = MR_triCount g
						local optNode = useOpt and (gTris > 300)
						local gTarget = gTris
						if optNode then gTarget = (gTris * ratio) as integer
						local r = MR_getMeshCached g optNode gTarget
						local m = r[1]
						local xf = undefined
						local flip = false
						if r[2] then (
							xf = g.objecttransform
							flip = (MR_det xf) < 0.0
						)
						MR_emitNode fs g m xf flip pivOff mmf hideEdges
						try ( free m ) catch ()
					) catch (
						skipped += 1
						local gn = g.name
						local em = getCurrentException()
						format "[Max>Revit] skipped node '%': %\n" gn em
					)
				)
				format "0\nENDSEC\n0\nEOF\n" to:fs
				close fs
			) catch (
				err = getCurrentException()
				try ( close fs ) catch ()
			)

			if err == undefined then (
				local mf = createFile (dir + "\\" + safe + ".mrmanifest")
				format "name=%\ncategory=%\ntris_before=%\ntris_after=%\n" fname it.cat totalTris MR_Tris to:mf
				format "size_mm=%,%,%\n" (MR_f ((mxx - mnx) * mmf)) (MR_f ((mxy - mny) * mmf)) (MR_f ((mxz - mnz) * mmf)) to:mf
				for k in MR_UsedLayers.keys do (
					local inf = MR_Layers[k]
					format "layer=%|%|%|%|%\n" k inf[1] inf[2] inf[3] inf[4] to:mf
				)
				close mf
				if useOpt and MR_Tris > (target * 1.3) then (
					append MR_Notes (fname + ":  asked for about " + (target as string) + " triangles but got " + (MR_Tris as string))
					format "[Max>Revit] WARNING: polygon reduction did not reach the target for %\n" fname
				)
				format "[Max>Revit] % : % -> % triangles\n" fname totalTris MR_Tris
				for k in MR_UsedLayers.keys do format "      %   <-   %\n" k MR_Debug[k]
				if skipped > 0 then format "      (% node(s) skipped, see messages above)\n" skipped
			)
		)
		MR_Override = undefined
		MR_Tag = ""
	)
	err
)

-- batch: every queued model is exported on its own; one failure never stops the others.
fn MR_exportAll items target hideEdges pivotMode dir scaleF pb lbl = (
	makeDir dir all:true
	local mmf = (MR_mmFactor()) * scaleF
	local ok = 0
	local fails = #()
	local used = Dictionary #string
	MR_Notes = #()
	MR_Methods = Dictionary #string
	local oldSel = selection as array
	undo off (
		for i = 1 to items.count do (
			local itm = items[i]
			local nm = itm.name
			local baseNm = nm
			local c = 1
			while used[nm] != undefined do (
				c += 1
				nm = baseNm + "_" + (c as string)
			)
			used[nm] = true
			lbl.text = "(" + (i as string) + "/" + (items.count as string) + ")  " + nm + " ..."
			try ( windows.processPostedMessages() ) catch ()
			local e = undefined
			try (
				e = MR_exportItem itm nm target hideEdges pivotMode dir mmf
			) catch (
				e = getCurrentException()
			)
			if e == undefined then ok += 1 else append fails (itm.name + ":  " + e)
			pb.value = 100.0 * i / items.count
		)
	)
	try ( if oldSel.count > 0 then select oldSel else clearSelection() ) catch ()
	MR_MeshCache = Dictionary #integer
	lbl.text = "Done: " + (ok as string) + " exported, " + (fails.count as string) + " failed.  -> " + dir
	if fails.count > 0 then (
		local msg = "These models could not be exported:\n"
		for f in fails do msg += "\n - " + f
		messageBox msg title:"Max > Revit Bridge"
	)
	if MR_Notes.count > 0 then (
		local nmsg = "Polygon reduction did not reach the target for:\n"
		for n in MR_Notes do nmsg += "\n - " + n
		nmsg += "\n\nOpen the MAXScript Listener (F11) and send me the lines starting with [Max>Revit]."
		messageBox nmsg title:"Max > Revit Bridge"
	)
)

------------------------------------------------------------------
-- UI
------------------------------------------------------------------
try ( destroyDialog MR_Roll ) catch ()

rollout MR_Roll ("Max > Revit Bridge  v" + MR_Version) width:380 (
	group "1  Models to export (batch queue)" (
		multiListBox lbItems "" height:8
		button btnAdd "Each group/object = 1 model" width:166 across:2
		button btnOne "Selection = 1 model" width:166
		button btnMerge "Merge rows" width:108 across:3
		button btnRemove "Remove rows" width:108
		button btnClear "Clear all" width:108
		edittext edName "" fieldWidth:215 across:2
		button btnRename "Rename" width:70
		dropdownList ddCat "Revit category:" items:MR_Categories
		button btnSetCat "Apply category to selected rows" width:340
	)
	group "2  Material override for selected rows (optional)" (
		colorPicker cpOvr "Colour:" color:(color 160 160 160) across:2
		spinner spOvrT "Transparency %:" range:[0,90,0] type:#integer fieldWidth:40
		button btnOvrSet "Apply override" width:166 across:2
		button btnOvrClr "Clear override" width:166
	)
	group "3  Geometry quality (triangles per model)" (
		radiobuttons rdQ "" labels:#("20k","40k","80k *","150k","100%","Custom") columns:3 default:3
		spinner spCustom "Custom limit:" range:[1000,5000000,80000] type:#integer fieldWidth:70 enabled:false
		button btnApply "APPLY quality to the queue (shows reduced counts)" width:340
	)
	group "4  Options" (
		spinner spScale "Scale factor:" range:[0.0001,100000.0,1.0] type:#float fieldWidth:70
		checkbox cbHide "Hide all internal edges (smooth look)" checked:true
		checkbox cbKeepN "Optimizer: keep normals" checked:true
		checkbox cbBorders "Optimizer: protect borders" checked:true
		checkbox cbFoliage "Grey leaf/frond materials -> green fallback" checked:true
		dropdownList ddPivot "Family origin:" items:#("Bottom centre of bounding box","Centre of bounding box","World origin (keep position)")
	)
	group "5  Exchange folder" (
		edittext edDir "" text:(MR_defaultDir()) fieldWidth:300
		button btnBrowse "Browse..." width:340
	)
	progressBar pb height:10 color:(color 70 130 200)
	label lblStatus "Ready." align:#left
	button btnExport "EXPORT ALL FOR REVIT" height:34 width:350

	fn refreshList = (
		local arr = for q in MR_Items collect (
			local tag = ""
			if q.ovr != undefined then tag = "  [colour override]"
			local cntTxt = (MR_fmtInt q.faces) + " tris"
			if q.red != undefined then cntTxt = (MR_fmtInt q.faces) + "  >  " + (MR_fmtInt q.red) + " tris"
			q.name + "   [" + q.cat + "]   " + cntTxt + tag
		)
		lbItems.items = arr
	)

	fn getTarget = (
		local t = 80000
		case rdQ.state of (
			1: t = 20000
			2: t = 40000
			3: t = 80000
			4: t = 150000
			5: t = 0
			6: t = spCustom.value
		)
		t
	)

	on btnAdd pressed do (
		local tops = #()
		for o in selection do ( appendIfUnique tops (MR_topOf o) )
		local added = 0
		for t in tops do (
			if not (MR_hasAncestorIn t tops) then (
				local exists = false
				for q in MR_Items do ( if (findItem q.nodes t) > 0 then exists = true )
				if not exists then (
					local geo = #()
					MR_collectGeo t geo
					if geo.count > 0 then (
						append MR_Items (MR_Item name:t.name nodes:#(t) cat:"Furniture" faces:(MR_countTris geo) ovr:undefined)
						added += 1
					)
				)
			)
		)
		refreshList()
		lblStatus.text = (added as string) + " model(s) added."
	)

	on btnOne pressed do (
		local tops = #()
		for o in selection do ( appendIfUnique tops (MR_topOf o) )
		local keep = #()
		for t in tops do ( if not (MR_hasAncestorIn t tops) then append keep t )
		local geo = #()
		for t in keep do MR_collectGeo t geo
		if geo.count > 0 then (
			local nm = keep[1].name
			if keep.count > 1 then nm += "_Set"
			append MR_Items (MR_Item name:nm nodes:keep cat:"Furniture" faces:(MR_countTris geo) ovr:undefined)
			refreshList()
			lblStatus.text = "Added 1 model made of " + (keep.count as string) + " object(s)."
		)
		else lblStatus.text = "Nothing selected (or only hidden objects)."
	)

	on btnRemove pressed do (
		local idxs = for i in lbItems.selection collect i
		for k = idxs.count to 1 by -1 do deleteItem MR_Items idxs[k]
		refreshList()
	)

	on btnClear pressed do (
		MR_Items = #()
		refreshList()
	)

	on btnMerge pressed do (
		local idxs = for i in lbItems.selection collect i
		if idxs.count >= 2 then (
			local firstIt = MR_Items[idxs[1]]
			for k = 2 to idxs.count do (
				local other = MR_Items[idxs[k]]
				for n in other.nodes do append firstIt.nodes n
				firstIt.faces += other.faces
			)
			for k = idxs.count to 2 by -1 do deleteItem MR_Items idxs[k]
			refreshList()
			lblStatus.text = "Merged into 1 family: " + firstIt.name
		)
		else lblStatus.text = "Select 2 or more rows to merge."
	)

	on btnRename pressed do (
		local idxs = for i in lbItems.selection collect i
		if idxs.count > 0 and edName.text != "" then (
			MR_Items[idxs[1]].name = edName.text
			refreshList()
		)
	)

	on btnSetCat pressed do (
		for i in lbItems.selection do MR_Items[i].cat = ddCat.selected
		refreshList()
	)

	on btnOvrSet pressed do (
		local c = cpOvr.color
		local ov = #((c.r as integer), (c.g as integer), (c.b as integer), spOvrT.value)
		for i in lbItems.selection do MR_Items[i].ovr = ov
		refreshList()
		lblStatus.text = "Colour override applied to the selected rows."
	)

	on btnOvrClr pressed do (
		for i in lbItems.selection do MR_Items[i].ovr = undefined
		refreshList()
	)

	on lbItems selectionEnd do (
		local idxs = for i in lbItems.selection collect i
		if idxs.count > 0 then (
			edName.text = MR_Items[idxs[1]].name
			local ci = findItem MR_Categories MR_Items[idxs[1]].cat
			if ci > 0 then ddCat.selection = ci
		)
	)

	on rdQ changed state do (
		spCustom.enabled = (state == 6)
		for q in MR_Items do q.red = undefined
		refreshList()
	)

	on spCustom changed val do (
		for q in MR_Items do q.red = undefined
		refreshList()
	)

	on btnApply pressed do (
		if MR_Items.count == 0 then lblStatus.text = "The queue is empty."
		else (
			MR_KeepN = cbKeepN.checked
			MR_Protect = cbBorders.checked
			local tgt = getTarget()
			try (
				MR_applyQuality MR_Items tgt pb lblStatus
				refreshList()
				local meth = ""
				for k in MR_Methods.keys do meth += k + " x" + ((MR_Methods[k]) as string) + "   "
				if tgt == 0 then lblStatus.text = "Quality 100%: nothing is reduced."
				else if meth == "" then lblStatus.text = "Applied. Models already under the limit were left as they are."
				else lblStatus.text = "Applied using: " + meth
				if MR_Notes.count > 0 then (
					local nmsg = "Could not reach the target for:\n"
					for nn in MR_Notes do nmsg += "\n - " + nn
					nmsg += "\n\nOpen the MAXScript Listener (F11) and send me the lines starting with [Max>Revit]."
					messageBox nmsg title:"Max > Revit Bridge"
				)
			) catch (
				messageBox ("Apply failed:\n" + (getCurrentException())) title:"Max > Revit Bridge"
			)
		)
	)

	on btnBrowse pressed do (
		local p = getSavePath caption:"Exchange folder (same folder is used in Revit)" initialDir:edDir.text
		if p != undefined then edDir.text = p
	)

	on btnExport pressed do (
		if MR_Items.count == 0 then messageBox "The queue is empty. Select objects and press 'Each group/object = 1 model'."
		else (
			local tgt = 80000
			case rdQ.state of (
				1: tgt = 20000
				2: tgt = 40000
				3: tgt = 80000
				4: tgt = 150000
				5: tgt = 0
				6: tgt = spCustom.value
			)
			MR_FoliageFallback = cbFoliage.checked
			MR_KeepN = cbKeepN.checked
			MR_Protect = cbBorders.checked
			try (
				MR_exportAll MR_Items tgt cbHide.checked ddPivot.selection edDir.text spScale.value pb lblStatus
			) catch (
				messageBox ("Export failed:\n" + (getCurrentException())) title:"Max > Revit Bridge"
			)
		)
	)
)

createDialog MR_Roll
