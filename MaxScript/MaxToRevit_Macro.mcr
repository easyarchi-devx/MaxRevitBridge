macroScript MR_Open
	category:"MaxToRevit"
	buttonText:"Max>Revit"
	toolTip:"Max to Revit Bridge - export models for Revit families"
	icon:#("MaxToRevit", 1)
(
	on execute do
	(
		local f = (getDir #userScripts) + "\\MaxToRevit\\MaxToRevit.ms"
		local loaded = false
		try ( loaded = (classOf MR_Roll == RolloutClass) ) catch ( loaded = false )
		if loaded then
		(
			try ( destroyDialog MR_Roll ) catch ()
			createDialog MR_Roll
		)
		else
		(
			if doesFileExist f then fileIn f
			else messageBox ("Max to Revit script not found:\n" + f + "\nRun MaxToRevit_Install.ms again.") title:"Max > Revit Bridge"
		)
	)
)
