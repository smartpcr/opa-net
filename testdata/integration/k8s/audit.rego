# Audit of Pods already in the cluster (suite 27, K8S-030). Authored in this repository.
#
# data.kubernetes.pods[namespace][name] holds the replicated Pod objects. violations lists one
# {namespace, name, message} per denial message admission.rego gives for a Pod, sorted.
package k8s.audit

import data.k8s.admission

violations := sort({v |
	some namespace, name
	pod := data.kubernetes.pods[namespace][name]
	some message in admission.pod_denials(pod)
	v := {"namespace": namespace, "name": name, "message": message}
})
