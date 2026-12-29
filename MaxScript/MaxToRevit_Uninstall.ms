-- Removes everything MaxToRevit_Install.ms installed. Restart 3ds Max afterwards.
(
	local files = #(
		(getDir #userStartupScripts) + "\\MaxToRevit_Menu.ms",
		(getDir #userMacros) + "\\MaxToRevit-MR_Open.mcr",
		(getDir #userScripts) + "\\MaxToRevit\\MaxToRevit.ms",
		(getDir #userIcons) + "\\MaxToRevit_24i.bmp", (getDir #userIcons) + "\\MaxToRevit_24a.bmp",
		(getDir #userIcons) + "\\MaxToRevit_16i.bmp", (getDir #userIcons) + "\\MaxToRevit_16a.bmp"
	)
	for f in files do ( if doesFileExist f then deleteFile f )
	messageBox "Removed. Restart 3ds Max to clear the menu." title:"Max > Revit Bridge"
)
