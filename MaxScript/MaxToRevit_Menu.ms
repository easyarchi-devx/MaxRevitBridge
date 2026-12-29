-- Adds a "Max > Revit" menu to the main menu bar at every 3ds Max startup.
(
	local menuName = "Max > Revit"
	try
	(
		local mm = menuMan
		local bar = mm.getMainMenuBar()
		-- remove leftovers (avoids duplicates if the UI layout was saved with the item)
		for i = bar.numItems() to 1 by -1 do
		(
			local itm = bar.getItem i
			if itm.getTitle() == menuName then bar.removeItemByPosition i
		)
		local old = mm.findMenu menuName
		if old != undefined then mm.unRegisterMenu old

		local sub = mm.createMenu menuName
		local act = mm.createActionItem "MR_Open" "MaxToRevit"
		sub.addItem act -1
		local subItem = mm.createSubMenuItem menuName sub
		bar.addItem subItem -1
		mm.updateMenuBar()
	) catch ( format "Max>Revit menu not added: %\n" (getCurrentException()) )
)
