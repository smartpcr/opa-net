# Azure storage account compliance (suite 28, AUTH-034). Authored in this repository.
#
# input is {"resources": [...]} in ARM resource shape. deny holds one message per storage account that allows
# plain HTTP and one per storage account whose minimum TLS version is below TLS1_2; a missing property counts as
# the insecure default.
package cloud

accepted_tls_versions := {"TLS1_2", "TLS1_3"}

storage_accounts contains account if {
	some account in input.resources
	account.type == "Microsoft.Storage/storageAccounts"
}

deny contains msg if {
	some account in storage_accounts
	object.get(account, ["properties", "supportsHttpsTrafficOnly"], false) != true
	msg := sprintf("storage account %q must require HTTPS", [account.name])
}

deny contains msg if {
	some account in storage_accounts
	not object.get(account, ["properties", "minimumTlsVersion"], "TLS1_0") in accepted_tls_versions
	msg := sprintf("storage account %q must use TLS1_2", [account.name])
}
