package features

import data.features.lib.add as add_up

# METADATA
# title: Allow
# description: Admins may act.
allow if {
	input.user.role == "admin"
	count(input.user.teams) > add_up(1, 2)
}

teams := concat(",",   input.user.teams)
