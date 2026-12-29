/*
  ONE-TIME INSTALLER for the Max > Revit Bridge.
  Drag this file into 3ds Max (keep it in the same folder as MaxToRevit.ms and the icons folder).
  It installs permanently:
    - the exporter script            -> <userScripts>\MaxToRevit\
    - the icon                        -> <userIcons>
    - the action (toolbar-ready)      -> <userMacros>   category "MaxToRevit"
    - the "Max > Revit" menu loader   -> <userStartupScripts>  (runs every time Max starts)
*/
(
	local here = getFilenamePath (getSourceFileName())
	local scriptsDir = (getDir #userScripts) + "\\MaxToRevit\\"
	local problems = #()

	fn mrCopy src dst = (
		local ok = false
		if doesFileExist src then (
			if doesFileExist dst then deleteFile dst
			ok = copyFile src dst
		)
		ok
	)

	makeDir scriptsDir all:true
	if not (mrCopy (here + "MaxToRevit.ms") (scriptsDir + "MaxToRevit.ms")) then append problems "MaxToRevit.ms"

	for sfx in #("24i","24a","16i","16a") do (
		local nm = "MaxToRevit_" + sfx + ".bmp"
		if not (mrCopy (here + "icons\\" + nm) ((getDir #userIcons) + "\\" + nm)) then append problems nm
	)

	local macroDst = (getDir #userMacros) + "\\MaxToRevit-MR_Open.mcr"
	if not (mrCopy (here + "MaxToRevit_Macro.mcr") macroDst) then append problems "MaxToRevit_Macro.mcr"

	local startDst = (getDir #userStartupScripts) + "\\MaxToRevit_Menu.ms"
	if not (mrCopy (here + "MaxToRevit_Menu.ms") startDst) then append problems "MaxToRevit_Menu.ms"

	if problems.count == 0 then (
		fileIn macroDst
		try ( colorMan.reInitIcons() ) catch ()
		fileIn startDst
		messageBox "Installed.\n\nUse the new  Max > Revit  menu in the menu bar (it will be there every time Max starts).\n\nOptional toolbar button: Customize > Customize User Interface > Toolbars tab > Category 'MaxToRevit' > drag 'Max>Revit' onto any toolbar." title:"Max > Revit Bridge"
	) else (
		local msg = "Some files were not found next to the installer:\n"
		for p in problems do msg += "  " + p + "\n"
		messageBox msg title:"Max > Revit Bridge"
	)
)
