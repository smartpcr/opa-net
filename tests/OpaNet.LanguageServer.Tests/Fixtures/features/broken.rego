package features.broken

deny if {
	x :=
}

limit  :=  3

warn if count(input.user.teams) > limit
